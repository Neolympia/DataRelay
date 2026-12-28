using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.AuditCopy;

// The log as one connection reads it, held against what the server was sent
// before: the newest entry sent has to be there still, the same one and not
// another under its number. A log that starts after it had its older months
// archived, and one that holds nothing may have had them all. From there on
// every entry has to be the next: one missing went while the file was being
// read.
internal sealed class CopiedLog(AuditCopyProgress.Sent? newest, Func<bool> isArchivedWhole)
{
    private AuditCopyProgress.Sent? _awaited = newest;

    // Read up to where the log ended once: what comes after was just written.
    private bool _following;

    public long Highest { get; private set; }

    // The lines read next, in order; none is the end of the log.
    public bool StillHolds(IReadOnlyList<AuditLogLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (AuditLogLine line in lines)
        {
            if (_awaited is { } sent && line.Sequence >= sent.Sequence)
            {
                bool archived = Highest == 0 && line.Sequence > sent.Sequence;
                if (!archived && (line.Sequence, line.Hash) != (sent.Sequence, sent.Hash))
                {
                    return false;
                }

                _awaited = null;
            }

            if (_following && Highest > 0 && line.Sequence > Highest + 1)
            {
                return false;
            }

            Highest = Math.Max(Highest, line.Sequence);
        }

        _following |= lines.Count == 0;
        return lines.Count > 0 || _awaited is null || isArchivedWhole();
    }
}
