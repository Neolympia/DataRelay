using DataRelay.Engine.Configuration;
using DataRelay.Engine.Programs;

namespace DataRelay.Engine.Runtime;

// What a revision of a running station does to its transactions: the ones
// changed or added start anew, the ones unchanged keep running, and the ones
// removed are left out of both. Every runner answers the PLC under the
// station's write timeout, which the programs do not carry, so a new one
// restarts them all.
internal sealed class TransactionRevision(IReadOnlyList<string> restarted, IReadOnlySet<string> kept)
{
    public IReadOnlyList<string> Restarted { get; } = restarted;

    public IReadOnlySet<string> Kept { get; } = kept;

    public static TransactionRevision Between(Station before, Station after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        bool answerTimeoutChanged = before.Timeouts.Write != after.Timeouts.Write;
        Dictionary<string, TransactionProgram> old = before.Transactions.ToDictionary(t => t.Name, StringComparer.Ordinal);
        List<string> restarted = [.. after.Transactions
            .Where(t => answerTimeoutChanged || !old.TryGetValue(t.Name, out TransactionProgram? was) || !was.Equals(t))
            .Select(t => t.Name)];
        HashSet<string> kept = new(after.Transactions.Select(t => t.Name).Except(restarted), StringComparer.Ordinal);
        return new TransactionRevision(restarted, kept);
    }
}
