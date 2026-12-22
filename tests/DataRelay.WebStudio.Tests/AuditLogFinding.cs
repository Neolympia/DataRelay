using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Tests;

// The entries a query finds, without whether each still matches its hash:
// most tests check what was written, and the studio only ever reads entries
// together with that mark.
public static class AuditLogFinding
{
    public static async Task<IReadOnlyList<AuditEntry>> FindAsync(this AuditLog log, AuditQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(log);
        return [.. (await log.FindPageAsync(query, ct)).Entries.Select(found => found.Entry)];
    }
}
