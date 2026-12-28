using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Audit;

// Walks the whole log, oldest first, checking that every line is the entry
// that was written (its hash) and that it follows the one before (the chain).
// After a problem the walk goes on from the damaged line's own hash, so each
// alteration is reported once, where it happened, rather than as everything
// after it being wrong. A line that does not read has no hash to go on from:
// the entry after it is out of chain only when no entry it may have stood for
// explains its number.
internal static class AuditVerifier
{
    // Enough to show where the damage is; a file of garbage would otherwise
    // report every line of it.
    public const int MaxProblems = 100;

    // Each file is read up to the length given, the end of its last whole
    // line. End is the last entry written, which has to be among them, or
    // null when nothing says which it was.
    public static async Task<AuditVerification> VerifyAsync(DataSeal seal, IReadOnlyList<(string File, long Length)> files, AuditEnd? end, CancellationToken ct)
    {
        List<AuditProblem> problems = [];
        long entries = 0;
        long? first = null;
        long? last = null;
        bool fromOrigin = false;
        string? previousHash = null;
        int unreadable = 0;
        int linesInTheLast = 0;
        bool reachesTheEnd = end is null;

        foreach ((string file, long length) in files)
        {
            IReadOnlyList<string?> lines = await AuditFormat.ReadLinesAsync(seal, file, length, ct);
            linesInTheLast = Path.GetFileName(file) == end?.File ? lines.Count : linesInTheLast;
            for (int index = 0; index < lines.Count; index++)
            {
                if (lines[index] is { } text && string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var at = new AuditProblem(Path.GetFileName(file), index + 1, AuditProblemKind.Unreadable);
                if (AuditFormat.Parse(lines[index]) is not { } line)
                {
                    Report(at);
                    unreadable++;
                    continue;
                }

                if (!line.IsIntact)
                {
                    Report(at with { Kind = AuditProblemKind.Altered });
                }
                else if (previousHash is not null && !Follows(line.Sequence, line.Previous))
                {
                    Report(at with { Kind = AuditProblemKind.OutOfChain });
                }

                // Months archived away are not a break: the log then simply
                // starts later, and says so. Starting with the note that they
                // were removed before their time, it is one.
                if (previousHash is null)
                {
                    if (line.IsIntact && line.ToFound()?.Entry.Action == AuditAction.AuditEndMissing)
                    {
                        Report(at with { Kind = AuditProblemKind.OutOfChain });
                    }

                    first = line.Sequence;
                    fromOrigin = line.Sequence == 1 && line.Previous == AuditFormat.Origin;
                }

                // An altered one is reported as such already.
                reachesTheEnd |= line.Sequence == end?.Sequence && (line.Hash == end.Hash || !line.IsIntact);
                entries++;
                last = line.Sequence;
                previousHash = line.Hash;
                unreadable = 0;
            }
        }

        // Lines that no longer read, at the end, may be the entries missing.
        if (!reachesTheEnd && !(unreadable > 0 && (last ?? 0) + unreadable >= end!.Sequence) && !(last > end!.Sequence))
        {
            Report(new AuditProblem(end.File, linesInTheLast + 1, AuditProblemKind.EndMissing));
        }

        return new AuditVerification(entries, first, last, fromOrigin, problems);

        // Right after the last entry read, it chains to it: unreadable lines
        // in between were put there, or torn by a crash the log carried on
        // from. Further on, it stands after entries that no longer read, as
        // many as those lines at most, whose hashes are not known.
        bool Follows(long sequence, string previous) =>
            sequence == last + 1
                ? previous == previousHash
                : sequence > last + 1 && sequence <= last + 1 + unreadable;

        void Report(AuditProblem problem)
        {
            if (problems.Count < MaxProblems)
            {
                problems.Add(problem);
            }
        }
    }
}

// FromOrigin is false when the oldest entry present is not the first ever
// written, which is what archiving the oldest months looks like.
public sealed record AuditVerification(
    long Entries,
    long? First,
    long? Last,
    bool FromOrigin,
    IReadOnlyList<AuditProblem> Problems)
{
    public bool Intact => Problems.Count == 0;
}

public sealed record AuditProblem(string File, int Line, AuditProblemKind Kind);

public enum AuditProblemKind
{
    // Not an entry at all: torn by a crash mid-write, edited into garbage, or
    // sealed for another month or under another key.
    Unreadable,

    // An entry, but not the one written: its text no longer matches its hash.
    Altered,

    // An intact entry that does not follow the one before it: entries in
    // between were removed, or inserted.
    OutOfChain,

    // The log stops before the last entry written: the newest were removed.
    EndMissing
}
