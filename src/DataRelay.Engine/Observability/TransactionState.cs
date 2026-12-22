using DataRelay.Engine.Programs;

namespace DataRelay.Engine.Observability;

// Mutable counters for one transaction, guarded by the station's lock. Kept
// as a class rather than a record so a run updates fields in place instead of
// allocating on every start.
internal sealed class TransactionState(TransactionProgram transaction)
{
    public long Runs { get; set; }

    public long Failures { get; set; }

    public RunOutcome LastOutcome { get; set; }

    public DateTimeOffset? LastRunAt { get; set; }

    public double? LastDurationMs { get; set; }

    public string? LastErrorMessage { get; set; }

    public TransactionSnapshot ToSnapshot()
    {
        return new TransactionSnapshot(
            transaction.Name,
            string.Join(", ", transaction.Steps.OfType<ExecuteStep>().Select(step => step.Procedure)),
            Runs,
            Failures,
            LastOutcome,
            LastRunAt,
            LastDurationMs,
            LastErrorMessage,
            transaction.OverclockMs);
    }
}
