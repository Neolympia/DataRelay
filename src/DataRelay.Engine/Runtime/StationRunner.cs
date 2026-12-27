using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// Keeps one station alive for as long as the engine runs: connect, arm every
// transaction, wait for the link to drop or a runner to fault, tear down,
// back off, connect again. A station that cannot reach its PLC retries
// forever on its own and never holds the others up.
//
// Its transactions can be revised while it is connected: the ones that did
// not change keep their runner, their watches and their run in flight,
// and only the ones changed, removed or added are stopped or started. With a
// hundred transactions on a line, editing one must not stall the other
// ninety-nine.
internal sealed partial class StationRunner : IDisposable
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    // Shown as the station's reason, in English as the protocols' are.
    private const string SlowToArm = "The PLC took too long to answer while the station was being armed, and a change to the station was waiting.";

    private readonly IPlcSessionFactory _plcFactory;
    private readonly IStationExecutors _executors;
    private readonly IStationObserver _observer;
    private readonly SemaphoreSlim _connectGate;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<StationRunner> _logger;
    private readonly StationWaits _waits;

    // Made before the first connection and kept across reconnections: a
    // credential changed while the station runs takes effect when somebody
    // applies or restarts the station, never because the link to the PLC
    // happened to drop.
    private volatile IProcedureExecutor? _executor;

    // Completed by a revision, which is how applying the station again
    // reaches a station whose credential would not serve it. A new one is put
    // in before each attempt to make the executor, so a revision made during
    // the attempt still ends the wait after it.
    private TaskCompletionSource _reapplied = NewRetry();

    // Guards the transaction set against a revision landing while the
    // station is arming or tearing down.
    private readonly SemaphoreSlim _changes = new(1, 1);

    // Completed by RetryNow to end the wait before the next attempt. A new
    // one is put in after a session that was armed ends, so a request made
    // while the station was connected never shortens a wait after a later
    // drop; one made during an attempt that then fails still ends the wait
    // after it, which is when trusting the PLC's certificate lands.
    private TaskCompletionSource _retry = NewRetry();

    private Station _station;
    private Serving? _serving;

    // Set while the station arms the transactions of a new session, holding
    // _changes; cancelled by a change that has waited long enough.
    private volatile CancellationTokenSource? _arming;
    private CancellationToken _stopping;

    public StationRunner(
        Station station,
        IPlcSessionFactory plcFactory,
        IStationExecutors executors,
        EngineState state,
        SemaphoreSlim connectGate,
        ILoggerFactory loggerFactory,
        StationWaits? waits = null)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(plcFactory);
        ArgumentNullException.ThrowIfNull(executors);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(connectGate);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _station = station;
        _plcFactory = plcFactory;
        _executors = executors;
        _observer = state.ForStation(station);
        _connectGate = connectGate;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<StationRunner>();
        _waits = waits ?? new StationWaits();
    }

    public string Name => _station.Name;

    public Station Station => _station;

    // Null until the first attempt to connect, which reads the credential
    // anew.
    public IProcedureExecutor? Executor => _executor;

    public void Dispose() => _changes.Dispose();

    // Somebody has just removed what kept the station from its PLC (trusted
    // its certificate, powered it on) and should not wait up to MaxBackoff
    // to see it connect: the wait ends now, and the next starts again from
    // the shortest. A connected station has nothing to retry.
    public void RetryNow() => Volatile.Read(ref _retry).TrySetResult();

    public async Task RunAsync(CancellationToken stopping)
    {
        _stopping = stopping;
        TimeSpan backoff = _waits.Backoff;

        while (!stopping.IsCancellationRequested)
        {
            bool unusable = false;
            IProcedureExecutor? executor = _executor ?? MakeExecutor(out unusable);
            if (executor is null)
            {
                if (unusable)
                {
                    await WaitForReapplyAsync(stopping);
                }
                else
                {
                    backoff = await WaitAsync(backoff, stopping);
                }

                continue;
            }

            IPlcSession? session = await ConnectAsync(stopping);
            if (session is null)
            {
                backoff = await WaitAsync(backoff, stopping);
                continue;
            }

            // Unhooked before closing, so a warning from a session already
            // gone never lands on the status of the next one.
            session.Warned += OnWarned;
            try
            {
                bool armed = await ServeAsync(session, executor, stopping);
                if (armed)
                {
                    backoff = _waits.Backoff;
                    Volatile.Write(ref _retry, NewRetry());
                }
            }
            finally
            {
                session.Warned -= OnWarned;
                await CloseAsync(session);
            }

            if (!stopping.IsCancellationRequested)
            {
                Log.Reconnecting(_logger, Name, backoff);
                backoff = await WaitAsync(backoff, stopping);
            }
        }

        Log.Stopped(_logger, Name);
    }

    private void OnWarned(object? sender, PlcWarning warning) => _observer.Warned(warning);

    // Made before the PLC is asked for anything: a station whose credential
    // will not serve it would otherwise open and close a session on its PLC
    // at every attempt. Unusable says the credential is at fault, which only
    // applying the station again can mend; otherwise the provider threw, a
    // bug worth logging and another attempt after the usual wait.
    private IProcedureExecutor? MakeExecutor(out bool unusable)
    {
        unusable = false;
        Volatile.Write(ref _reapplied, NewRetry());
        Station station = _station;
        try
        {
            if (_executors.TryCreate(station.Database, out IProcedureExecutor? executor, out string? problem))
            {
                _executor = executor;
                return executor;
            }

            unusable = true;
            Log.CredentialUnusable(_logger, Name, problem);
            _observer.CredentialUnusable(problem);
            return null;
        }
        catch (Exception ex)
        {
            Log.ExecutorCrashed(_logger, ex, Name);
            _observer.Disconnected(ex.Message);
            return null;
        }
    }

    // Until the station is applied again, or stops.
    private async Task WaitForReapplyAsync(CancellationToken stopping)
    {
        Task reapplied = Volatile.Read(ref _reapplied).Task;
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        await Task.WhenAny(Task.Delay(Timeout.Infinite, waiting.Token), reapplied);
        await waiting.CancelAsync();
    }

    // The gate staggers connections across stations: 256 certificate
    // handshakes at once would peg the CPU for nothing. The turn is given back
    // when the attempt ends or has lasted ConnectTurn: past it the attempt is
    // waiting for the PLC, not working here, and a few that accept a
    // connection and keep silent would leave the other stations no turn.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A factory that throws something unexpected is a bug worth logging, not a reason to take 255 other stations down with it.")]
    private async Task<IPlcSession?> ConnectAsync(CancellationToken stopping)
    {
        try
        {
            await _connectGate.WaitAsync(stopping);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            Task<IPlcSession> connecting;
            try
            {
                _observer.Connecting();
                connecting = _plcFactory.ConnectAsync(_station.Plc, stopping);
                await ((Task)connecting).WaitAsync(_waits.ConnectTurn, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            finally
            {
                _connectGate.Release();
            }

            return await connecting;
        }
        catch (TransactionException ex)
        {
            Log.ConnectFailed(_logger, Name, ex.Error.Detail);
            _observer.Disconnected(ex.Error.Detail);
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.ConnectCrashed(_logger, ex, Name);
            _observer.Disconnected(ex.Message);
            return null;
        }
    }

    // A session that cannot even close cleanly is gone all the same; the
    // station's job is to connect again, not to stop over it.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Whatever closing throws, the station goes on to reconnect; the failure is logged.")]
    private async Task CloseAsync(IPlcSession session)
    {
        try
        {
            await session.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.CloseCrashed(_logger, ex, Name);
        }
    }

    // Applies a revised configuration with the same station-wide settings,
    // transaction by transaction. Removed and changed transactions let their
    // run in flight finish first, then the changed and added ones are armed
    // on the same session. When the station is not connected there is
    // nothing to stop, and the next connection arms the new set.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A revision that fails halfway is recovered by starting over, never by leaving the station half armed.")]
    public async Task ReviseAsync(Station revised)
    {
        ArgumentNullException.ThrowIfNull(revised);

        await TakeTurnToChangeAsync();
        try
        {
            TransactionRevision revision = TransactionRevision.Between(_station, revised);
            IReadOnlyList<string> restarted = revision.Restarted;
            IReadOnlySet<string> keep = revision.Kept;

            _station = revised;
            if (_serving is not { } serving)
            {
                _observer.Revised(revised, restarted);
                Volatile.Read(ref _reapplied).TrySetResult();
                return;
            }

            List<ProgramRunner> leaving = [.. serving.Runners.Where(pair => !keep.Contains(pair.Key)).Select(pair => pair.Value)];
            foreach (ProgramRunner runner in leaving)
            {
                serving.Runners.Remove(runner.Name);
            }

            bool stopped = await StopRunnersAsync(leaving);
            _observer.Revised(revised, restarted);
            if (!stopped)
            {
                // A runner that failed to stop may still hold its watches:
                // starting over on a fresh session lets go of them all.
                serving.Faulted.TrySetResult();
                return;
            }

            try
            {
                using var arming = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
                arming.CancelAfter(_waits.RevisionArming);
                foreach (TransactionProgram transaction in revised.Transactions.Where(t => !keep.Contains(t.Name)))
                {
                    await ArmAsync(serving, transaction, arming.Token);
                }

                Log.Revised(_logger, Name, restarted.Count, keep.Count);
            }
            catch (TransactionException ex)
            {
                // The session is failing under us. Starting over arms the
                // whole revised set on a fresh one.
                Log.ArmFailed(_logger, Name, ex.Error.Detail);
                serving.Faulted.TrySetResult();
            }
            catch (OperationCanceledException)
            {
                // Too slow for whoever waits for the change, and with them
                // everybody changing another station.
                Log.ArmFailed(_logger, Name, SlowToArm);
                serving.Faulted.TrySetResult();
            }
            catch (Exception ex)
            {
                Log.ServeCrashed(_logger, ex, Name);
                serving.Faulted.TrySetResult();
            }
        }
        finally
        {
            _changes.Release();
        }
    }

    // A change waits for a station being armed only so long: every change to
    // any other station waits behind it, and a PLC that keeps its session
    // alive but answers slowly could take minutes for each transaction.
    private async Task TakeTurnToChangeAsync()
    {
        if (await _changes.WaitAsync(_waits.ArmingPatience, CancellationToken.None))
        {
            return;
        }

        try
        {
            if (_arming is { } arming)
            {
                await arming.CancelAsync();
            }
        }
        catch (ObjectDisposedException)
        {
            // Armed in the meantime.
        }

        await _changes.WaitAsync(CancellationToken.None);
    }

    // Arms every transaction and then waits for whichever comes first: the
    // link dropping, a runner failing to answer the PLC, or shutdown. Returns
    // whether the station was ever fully armed, which is what resets the
    // backoff.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Whatever goes wrong while serving, the station must log it and start over; a run that ends in an exception leaves the line without answers and nobody told.")]
    private async Task<bool> ServeAsync(IPlcSession session, IProcedureExecutor executor, CancellationToken stopping)
    {
        Station station = _station;
        // A burst of starts on one station must not swamp its database.
        using var executeGate = new SemaphoreSlim(station.MaxConcurrentExecutions);
        Serving? serving = null;
        bool armed = false;

        try
        {
            var context = new RunnerContext(
                executor,
                executeGate,
                _observer,
                _loggerFactory.CreateLogger<ProgramRunner>());
            serving = new Serving(session, context);

            await _changes.WaitAsync(stopping);
            try
            {
                using var arming = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                _arming = arming;
                foreach (TransactionProgram transaction in _station.Transactions)
                {
                    await ArmAsync(serving, transaction, arming.Token);
                }

                _serving = serving;
                armed = true;
                Log.Armed(_logger, Name, serving.Runners.Count);
                _observer.Connected();
            }
            finally
            {
                _arming = null;
                _changes.Release();
            }

            using var stopped = new CancellationTokenSource();
            using CancellationTokenRegistration registration = stopping.Register(() => stopped.Cancel());
            await Task.WhenAny(session.SessionLost, serving.Faulted.Task, Task.Delay(Timeout.Infinite, stopped.Token));

            string? lost = session.SessionLost.IsCompleted ? await session.SessionLost : null;
            if (lost is not null)
            {
                Log.SessionLost(_logger, Name, lost);
            }

            _observer.Disconnected(lost);
            return true;
        }
        catch (TransactionException ex)
        {
            Log.ArmFailed(_logger, Name, ex.Error.Detail);
            _observer.Disconnected(ex.Error.Detail);
            return false;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return armed;
        }
        catch (OperationCanceledException)
        {
            Log.ArmFailed(_logger, Name, SlowToArm);
            _observer.Disconnected(SlowToArm);
            return false;
        }
        catch (Exception ex)
        {
            Log.ServeCrashed(_logger, ex, Name);
            _observer.Disconnected(ex.Message);
            return false;
        }
        finally
        {
            // No revision may touch the runners once the station is letting
            // go of them.
            await _changes.WaitAsync(CancellationToken.None);
            _serving = null;
            _changes.Release();

            // All at once: each runner waits for its own run in flight to
            // answer the PLC, and a station with many transactions should
            // stop in the time of its slowest run, not of all of them in turn.
            if (serving is not null)
            {
                await StopRunnersAsync(serving.Runners.Values);
            }
        }
    }

    // Together, each waiting for its own run in flight. One whose stop throws
    // is logged, and false says so, never an exception out of here: thrown
    // from the station's loop it would end the station for good. Nobody can
    // cancel a stop, so a cancellation is a failure like any other.
    private async Task<bool> StopRunnersAsync(IEnumerable<ProgramRunner> runners)
    {
        try
        {
            await Task.WhenAll(runners.Select(runner => runner.DisposeAsync().AsTask()));
            return true;
        }
        catch (Exception ex)
        {
            Log.StopCrashed(_logger, ex, Name);
            return false;
        }
    }

    // A session already over arms nothing more: one whose certificate is no
    // longer trusted still answers, and would start runs for a PLC just
    // refused.
    private async Task ArmAsync(Serving serving, TransactionProgram transaction, CancellationToken ct)
    {
        if (serving.Session.SessionLost is { IsCompleted: true } lost)
        {
            throw new TransactionException(new TransactionError(ErrorCode.PlcWatchFailed, await lost));
        }

        var runner = new ProgramRunner(transaction, serving.Session, serving.Context, _station.Timeouts.Write);
        runner.Faulted += (_, error) =>
        {
            Log.RunnerFaulted(_logger, Name, transaction.Name, (int)error.Code, error.Detail);
            serving.Faulted.TrySetResult();
        };

        serving.Runners[transaction.Name] = runner;
        await runner.ArmAsync(ct);
    }

    // What belongs to one connection: the session, what its runners share,
    // and the runners themselves by transaction name.
    private sealed class Serving(IPlcSession session, RunnerContext context)
    {
        public IPlcSession Session { get; } = session;

        public RunnerContext Context { get; } = context;

        public Dictionary<string, ProgramRunner> Runners { get; } = new(StringComparer.Ordinal);

        public TaskCompletionSource Faulted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static TimeSpan Grow(TimeSpan backoff)
    {
        return backoff >= MaxBackoff ? MaxBackoff : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
    }

    // Waits out the backoff, or less when somebody asks to retry now, and
    // answers the next one. Stopping ends the wait too; the loop condition
    // then ends the run.
    private async Task<TimeSpan> WaitAsync(TimeSpan backoff, CancellationToken stopping)
    {
        Task retry = Volatile.Read(ref _retry).Task;
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        await Task.WhenAny(Task.Delay(backoff, waiting.Token), retry);
        await waiting.CancelAsync();

        if (!retry.IsCompleted)
        {
            return Grow(backoff);
        }

        Volatile.Write(ref _retry, NewRetry());
        return _waits.Backoff;
    }

    private static TaskCompletionSource NewRetry() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static partial class Log
    {
        [LoggerMessage(4000, LogLevel.Information, "Station {Station}: armed {Count} transaction(s).")]
        public static partial void Armed(ILogger logger, string station, int count);

        [LoggerMessage(4001, LogLevel.Warning, "Station {Station}: could not connect: {Detail}")]
        public static partial void ConnectFailed(ILogger logger, string station, string detail);

        [LoggerMessage(4007, LogLevel.Error, "Station {Station}: the PLC session factory threw instead of reporting a connection failure.")]
        public static partial void ConnectCrashed(ILogger logger, Exception exception, string station);

        [LoggerMessage(4010, LogLevel.Error, "Station {Station}: closing the PLC session failed.")]
        public static partial void CloseCrashed(ILogger logger, Exception exception, string station);

        [LoggerMessage(4009, LogLevel.Error, "Station {Station}: unexpected failure while serving. Reconnecting.")]
        public static partial void ServeCrashed(ILogger logger, Exception exception, string station);

        [LoggerMessage(4002, LogLevel.Warning, "Station {Station}: could not arm a transaction: {Detail}")]
        public static partial void ArmFailed(ILogger logger, string station, string detail);

        [LoggerMessage(4003, LogLevel.Warning, "Station {Station}: {Reason}")]
        public static partial void SessionLost(ILogger logger, string station, string reason);

        [LoggerMessage(4004, LogLevel.Error, "Station {Station}: transaction {Transaction} faulted with {Code}: {Detail}. Reconnecting.")]
        public static partial void RunnerFaulted(ILogger logger, string station, string transaction, int code, string detail);

        [LoggerMessage(4005, LogLevel.Information, "Station {Station}: reconnecting in {Delay}.")]
        public static partial void Reconnecting(ILogger logger, string station, TimeSpan delay);

        [LoggerMessage(4008, LogLevel.Information, "Station {Station}: revised; {Restarted} transaction(s) restarted, {Kept} left running.")]
        public static partial void Revised(ILogger logger, string station, int restarted, int kept);

        [LoggerMessage(4011, LogLevel.Warning, "Station {Station}: its credential will not serve it, and it waits to be applied again: {Detail}")]
        public static partial void CredentialUnusable(ILogger logger, string station, string detail);

        [LoggerMessage(4012, LogLevel.Error, "Station {Station}: the database provider threw while making the station's executor.")]
        public static partial void ExecutorCrashed(ILogger logger, Exception exception, string station);

        [LoggerMessage(4013, LogLevel.Error, "Station {Station}: stopping a transaction's runner failed. Reconnecting.")]
        public static partial void StopCrashed(ILogger logger, Exception exception, string station);

        [LoggerMessage(4006, LogLevel.Information, "Station {Station}: stopped.")]
        public static partial void Stopped(ILogger logger, string station);
    }
}
