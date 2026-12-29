using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// One armed transaction written as blocks. Idle it costs nothing: it holds a
// watch per tag its start condition names and wakes only when one
// changes. A run goes through the blocks top to bottom, once.
//
// A start seen on a condition of more than one tag is confirmed first, by
// reading again the tags compared (see StartRequest). Until it is, nothing is
// written to the PLC and no run in flight is superseded; refused, it leaves no
// trace. With no run in flight a short first READ goes in the same request, so
// that confirming costs no round trip; a long one stays apart, since the last
// answer is cleared only once the start is confirmed and the PLC would go on
// seeing it for all that time.
//
// A start that comes while a run is in flight is a newer request, and only
// the newest gets an answer, since the answer carries no request id: an
// answer to the older would be read as the answer to the newer. The older run stops at the first safe
// point - a block not yet begun does not begin, a procedure already running
// finishes, since only its own timeout cuts off what reached the database -
// and from then on writes nothing to the PLC. A procedure may so run for a
// request that never hears back, which is why procedures must be idempotent
// and transactional. The newer run starts only once the older is over.
// Stopping is the other way round: nothing is cancelled, the runner stops
// listening and waits for the run in flight to finish and answer. The wait is bounded by the
// blocks' own timeouts.
internal sealed partial class ProgramRunner : IAsyncDisposable
{
    // How long after a refused start the condition is read once more, when
    // nothing heard since made it false: longer than a PLC takes to report a
    // change, or a run could start twice for one request.
    private static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(1);

    private readonly TransactionProgram _program;
    private readonly ConditionWatch _watch;
    private readonly ProgramSteps _steps;
    private readonly ProgramAnswer _answer;
    private readonly StartConfirmation _confirmation;
    private readonly IPlcSession _plc;
    private readonly RunnerContext _context;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private IAsyncDisposable? _watching;

    private Run? _current;

    // The start being confirmed, not yet a run.
    private Run? _asked;
    private bool _closing;

    // AnswerTimeout bounds the writes that belong to no block: clearing the
    // last answer when a run starts, and answering when it ends.
    public ProgramRunner(TransactionProgram program, IPlcSession plc, RunnerContext context, TimeSpan answerTimeout)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(plc);
        ArgumentNullException.ThrowIfNull(context);

        _program = program;
        _watch = new ConditionWatch(program.Start);
        _steps = new ProgramSteps(program, plc, context);
        _answer = new ProgramAnswer(program, plc, context, answerTimeout);
        _confirmation = new StartConfirmation(program, _watch.Compared, plc, answerTimeout);
        _plc = plc;
        _context = context;
        _logger = context.Logger;
    }

    // Raised when even the answer could not be written: the PLC is being
    // left without one and the station has to know.
    public event EventHandler<TransactionError>? Faulted;

    public string Name => _program.Name;

    public async Task ArmAsync(CancellationToken ct)
    {
        _watching = await _plc.WatchAsync(_watch.Tags, _program.OverclockMs, OnValues, ct);
    }

    // Completes once the start being confirmed at the time of the call is
    // settled and the run then in flight has finished.
    public async Task DrainAsync()
    {
        Task asked;
        lock (_gate)
        {
            asked = _asked?.Task ?? Task.CompletedTask;
        }

        await asked;
        Task current;
        lock (_gate)
        {
            current = _current?.Task ?? Task.CompletedTask;
        }

        await current;
    }

    public async ValueTask DisposeAsync()
    {
        Run? asked;
        Run? current;
        lock (_gate)
        {
            _closing = true;
            asked = Held(_asked);
            current = _current;
        }

        // A start not confirmed yet is not a run: it is left to the PLC, as
        // one that arrives from here on.
        asked?.Cancel();
        await (asked?.Task ?? Task.CompletedTask);

        if (current is { Task.IsCompleted: false })
        {
            Log.Draining(_logger, Name);
            await current.Task;
        }

        if (_watching is { } watching)
        {
            await watching.DisposeAsync();
        }
    }

    private void OnValues(IReadOnlyList<WatchedValue> heard, bool isFirst)
    {
        (Run? asked, Run? superseded) = Decide(heard, isFirst);

        // Outside the lock: a cancellation runs the superseded run's own
        // continuations inline, which must not run holding it.
        asked?.Cancel();
        superseded?.Cancel();
    }

    // Starts a run, or its confirmation, when the values say so, and answers
    // the older start it replaces and the run in flight it supersedes, each
    // held so that its source outlives the cancel.
    private (Run? Asked, Run? Superseded) Decide(IReadOnlyList<WatchedValue> heard, bool isFirst)
    {
        lock (_gate)
        {
            // A condition the values cannot even be compared with, or a value
            // the tag's type cannot hold, is still a run: the operator finds
            // out through the answer, not just the log. On the first values it
            // only means there is no baseline.
            TransactionError? evaluationError = null;
            bool starts;
            try
            {
                starts = _watch.Observe(heard, isFirst);
            }
            catch (TransactionException ex)
            {
                starts = !isFirst;
                evaluationError = ex.Error;
            }

            // A start that arrives while the runner is stopping is left to the
            // PLC's own timeout and retry, as it would be across a restart. So
            // is one from a session already given up, which goes on speaking
            // until the station has closed it: the PLC may be one whose
            // trust was just taken away.
            if (!starts || _closing || _plc.SessionLost.IsCompleted)
            {
                return (null, null);
            }

            Run? older = Held(_asked);
            if (evaluationError is null && _watch.Request is { } request)
            {
                var asked = new Run();
                _asked = asked;
                CancellationToken token = asked.Token;
                asked.Task = Task.Run(() => ConfirmAsync(asked, request, older?.Task ?? Task.CompletedTask, token));
                return (older, null);
            }

            _asked = null;
            return (older, Begin(evaluationError, null));
        }
    }

    // Confirms a start and begins its run. A read that fails is an error of the
    // run, so the operator finds out through the answer.
    private async Task ConfirmAsync(Run asked, StartRequest request, Task older, CancellationToken ct)
    {
        try
        {
            // Two reads for one start condition never overlap.
            await older;
            for (bool first = true; ; first = false)
            {
                bool alone;
                lock (_gate)
                {
                    alone = _current is not { Finished: false };
                }

                ConfirmedStart start = await _confirmation.ReadAsync(request, alone, ct);
                (bool again, Run? superseded) = Settle(asked, start, first);
                superseded?.Cancel();
                if (!again)
                {
                    return;
                }

                await Task.Delay(SecondLook, ct);
                lock (_gate)
                {
                    if (!_watch.LooksTrue)
                    {
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A newer start took its place, or the runner is stopping.
        }
        finally
        {
            lock (_gate)
            {
                asked.Finished = true;
            }

            asked.Dispose();
        }
    }

    // Begins the run of a start that holds, and says whether a refused one is
    // worth reading again.
    private (bool Again, Run? Superseded) Settle(Run asked, ConfirmedStart start, bool first)
    {
        lock (_gate)
        {
            if (_asked != asked || _closing || _plc.SessionLost.IsCompleted)
            {
                return (false, null);
            }

            if (start.Holds)
            {
                _asked = null;
                _watch.Confirm();
                return (false, Begin(start.Error, start));
            }

            if (first)
            {
                Log.StartRefused(_logger, Name);
            }

            return (_watch.Refuse() || !first, null);
        }
    }

    // One still going, held for whoever is about to cancel it. Under the lock.
    private static Run? Held(Run? run)
    {
        if (run is not { Finished: false })
        {
            return null;
        }

        run.Hold();
        return run;
    }

    // Begins a run and answers the one in flight it supersedes. Under the lock.
    private Run? Begin(TransactionError? error, ConfirmedStart? start)
    {
        // The last run is kept to be awaited, but only one still going
        // is being superseded; one that already answered is just the
        // previous run.
        Run? previous = _current;
        Run? superseded = Held(previous);
        if (superseded is not null)
        {
            Log.Superseding(_logger, Name);
        }

        var run = new Run();
        _current = run;

        // Never on the thread that delivered the value: a session may
        // deliver every watched value of the station on that one.
        CancellationToken token = run.Token;
        run.Task = Task.Run(() => RunAfterAsync(run, previous?.Task, error, start, token));
        return superseded;
    }

    private async Task RunAfterAsync(Run run, Task? superseded, TransactionError? error, ConfirmedStart? start, CancellationToken ct)
    {
        try
        {
            if (superseded is not null)
            {
                await superseded;
            }

            if (!ct.IsCancellationRequested)
            {
                await RunAsync(error, start, ct);
            }
        }
        finally
        {
            // Under the same lock that decides whether to supersede, so a
            // start never holds a run that has already let go of its source.
            lock (_gate)
            {
                run.Finished = true;
            }

            run.Dispose();
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A fail-safe run must reach its answer whatever went wrong; the failure is reported to the PLC, not swallowed.")]
    private async Task RunAsync(TransactionError? error, ConfirmedStart? start, CancellationToken ct)
    {
        // Confirming the start is part of how long the run took.
        TimeSpan confirming = start?.Took ?? TimeSpan.Zero;
        long startedAt = Stopwatch.GetTimestamp() - (long)(confirming.TotalSeconds * Stopwatch.Frequency);
        Log.RunStarted(_logger, Name);
        _context.Observer.RunStarted(Name);

        try
        {
            if (error is null)
            {
                try
                {
                    await _answer.ClearAsync(start is { FirstRead: null } ? confirming : TimeSpan.Zero, ct);
                    await _steps.RunAsync(start?.FirstRead, ct);
                }
                catch (TransactionException ex)
                {
                    error = ex.Error;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    error = new TransactionError(ErrorCode.UnexpectedFailure, ex.Message);
                    Log.UnexpectedFailure(_logger, ex, Name);
                }
            }

            if (ct.IsCancellationRequested)
            {
                Superseded();
                return;
            }

            if (await _answer.GiveAsync(error, startedAt, ct) is { } fault)
            {
                Faulted?.Invoke(this, fault);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Superseded();
        }
    }

    private void Superseded()
    {
        Log.RunSuperseded(_logger, Name);
        _context.Observer.RunSuperseded(Name);
    }

    // One run, and the means to supersede it. Every run gets its own
    // source, released when it ends: a line makes millions of runs over
    // months of uptime, and none of them should outlive its answer. The run
    // holds its source, and so does a start cancelling it; the last of the
    // two to let go disposes it: Dispose is the run letting go.
    private sealed class Run : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();
        private int _holders = 1;

        public CancellationToken Token => _cancellation.Token;

        public Task Task { get; set; } = Task.CompletedTask;

        public bool Finished { get; set; }

        public void Hold() => Interlocked.Increment(ref _holders);

        public void Dispose() => Release();

        private void Release()
        {
            if (Interlocked.Decrement(ref _holders) == 0)
            {
                _cancellation.Dispose();
            }
        }

        public void Cancel()
        {
            try
            {
                _cancellation.Cancel();
            }
            finally
            {
                Release();
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(1100, LogLevel.Debug, "Transaction {Transaction}: run started.")]
        public static partial void RunStarted(ILogger logger, string transaction);

        [LoggerMessage(1103, LogLevel.Warning, "Transaction {Transaction}: started again; the run in flight is superseded by the newer request.")]
        public static partial void Superseding(ILogger logger, string transaction);

        [LoggerMessage(1104, LogLevel.Information, "Transaction {Transaction}: run superseded, no answer written.")]
        public static partial void RunSuperseded(ILogger logger, string transaction);

        [LoggerMessage(1105, LogLevel.Error, "Transaction {Transaction}: unexpected failure.")]
        public static partial void UnexpectedFailure(ILogger logger, Exception exception, string transaction);

        [LoggerMessage(1108, LogLevel.Information, "Transaction {Transaction}: start not confirmed: read again, its condition was not true, so nothing ran.")]
        public static partial void StartRefused(ILogger logger, string transaction);

        [LoggerMessage(1107, LogLevel.Information, "Transaction {Transaction}: stopping; letting the run in flight finish first.")]
        public static partial void Draining(ILogger logger, string transaction);
    }
}
