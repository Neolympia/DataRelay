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
    private readonly TransactionProgram _program;
    private readonly ConditionWatch _watch;
    private readonly ProgramSteps _steps;
    private readonly ProgramAnswer _answer;
    private readonly IPlcSession _plc;
    private readonly RunnerContext _context;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly List<IAsyncDisposable> _watches = [];

    private Run? _current;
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
        foreach (PlcTag tag in _watch.Tags)
        {
            string address = tag.Address;
            _watches.Add(await _plc.WatchAsync(tag, _program.OverclockMs, (value, unreadable, first) => OnValue(address, value, unreadable, first), ct));
        }
    }

    // Completes once the run in flight at the time of the call has finished.
    public Task DrainAsync()
    {
        lock (_gate)
        {
            return _current?.Task ?? Task.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Run? current;
        lock (_gate)
        {
            _closing = true;
            current = _current;
        }

        if (current is { Task.IsCompleted: false })
        {
            Log.Draining(_logger, Name);
            await current.Task;
        }

        foreach (IAsyncDisposable watch in _watches)
        {
            await watch.DisposeAsync();
        }
    }

    private void OnValue(string address, object? value, TransactionError? unreadable, bool isFirst)
    {
        Run? superseding = Decide(address, value, unreadable, isFirst);

        // Outside the lock: a cancellation runs the superseded run's own
        // continuations inline, which must not run holding it.
        superseding?.Cancel();
    }

    // Starts a run when the value says so, and answers the run in flight it
    // supersedes, held so that its source outlives the cancel.
    private Run? Decide(string address, object? value, TransactionError? unreadable, bool isFirst)
    {
        lock (_gate)
        {
            // A condition the values cannot even be compared with, or a value
            // the tag's type cannot hold, is still a run: the operator finds
            // out through the answer, not just the log. On the first values it
            // only means there is no baseline. An unreadable value is watched
            // as unknown, so the next good one counts as a change.
            TransactionError? evaluationError = unreadable;
            bool starts;
            try
            {
                starts = _watch.Observe(address, value, isFirst);
            }
            catch (TransactionException ex)
            {
                starts = !isFirst;
                evaluationError ??= ex.Error;
            }

            if (unreadable is not null)
            {
                starts = !isFirst;
            }

            // A start that arrives while the runner is stopping is left to the
            // PLC's own timeout and retry, as it would be across a restart.
            if (!starts || _closing)
            {
                return null;
            }

            // The last run is kept to be awaited, but only one still going
            // is being superseded; one that already answered is just the
            // previous run.
            Run? superseded = _current;
            Run? superseding = null;
            if (superseded is { Finished: false })
            {
                superseded.Hold();
                superseding = superseded;
                Log.Superseding(_logger, Name);
            }

            var run = new Run();
            _current = run;

            // Never on the thread that delivered the value: a session may
            // deliver every watched value of the station on that one.
            CancellationToken token = run.Token;
            run.Task = Task.Run(() => RunAfterAsync(run, superseded?.Task, evaluationError, token));
            return superseding;
        }
    }

    private async Task RunAfterAsync(Run run, Task? superseded, TransactionError? evaluationError, CancellationToken ct)
    {
        try
        {
            if (superseded is not null)
            {
                await superseded;
            }

            if (!ct.IsCancellationRequested)
            {
                await RunAsync(evaluationError, ct);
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
    private async Task RunAsync(TransactionError? error, CancellationToken ct)
    {
        long startedAt = Stopwatch.GetTimestamp();
        Log.RunStarted(_logger, Name);
        _context.Observer.RunStarted(Name);

        try
        {
            if (error is null)
            {
                try
                {
                    await _answer.ClearAsync(ct);
                    await _steps.RunAsync(ct);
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

        [LoggerMessage(1107, LogLevel.Information, "Transaction {Transaction}: stopping; letting the run in flight finish first.")]
        public static partial void Draining(ILogger logger, string transaction);
    }
}
