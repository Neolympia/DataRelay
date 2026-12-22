using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Tests.Runtime;

// Records every call and can be told to take time, fail, or blow up, so a
// test can steer the runner down each of its paths.
public sealed class FakeProcedureExecutor : IProcedureExecutor
{
    private readonly object _gate = new();
    private readonly List<IReadOnlyList<object?>> _calls = [];
    private readonly List<string> _procedures = [];
    private int _inFlight;

    // Left unset, every call answers with a zero for each output its
    // signature declares, which is what a well-behaved procedure does.
    public IReadOnlyList<object?>? Outputs { get; set; }

    public TimeSpan Delay { get; set; }

    public TransactionError? Failure { get; set; }

    // Thrown instead of an answer, as a client in a state nobody foresaw.
    public Exception? Crash { get; set; }

    // Released once per call as it begins, so a test can wait until the
    // runner is genuinely inside the execute phase before acting.
    public SemaphoreSlim Started { get; } = new(0);

    public int Cancelled { get; private set; }

    public int MaxConcurrent { get; private set; }

    public IReadOnlyList<IReadOnlyList<object?>> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    // The procedures each call named, in order, for programs with several.
    public IReadOnlyList<string> Procedures
    {
        get
        {
            lock (_gate)
            {
                return [.. _procedures];
            }
        }
    }

    // Outputs per procedure name, for programs whose procedures answer
    // differently; any other procedure answers with Outputs.
    public Dictionary<string, IReadOnlyList<object?>> OutputsOf { get; } = [];

    public async Task<IReadOnlyList<object?>> CallAsync(ProcedureCall request, CancellationToken ct)
    {
        string procedure = request.Procedure;
        lock (_gate)
        {
            _calls.Add([.. request.Inputs.Select(input => input.Value)]);
            _procedures.Add(procedure);
            _inFlight++;
            MaxConcurrent = Math.Max(MaxConcurrent, _inFlight);
        }

        Started.Release();

        try
        {
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, ct);
            }
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                Cancelled++;
            }

            throw;
        }
        finally
        {
            lock (_gate)
            {
                _inFlight--;
            }
        }

        if (Crash is not null)
        {
            throw Crash;
        }

        if (Failure is not null)
        {
            throw new TransactionException(Failure);
        }

        return OutputsOf.GetValueOrDefault(procedure) ?? Outputs ?? [.. request.Outputs.Select(_ => (object?)0)];
    }
}
