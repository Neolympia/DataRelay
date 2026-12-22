using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// The snapshot waiting for the next start, discarded: built once for the
// route and for the MCP tool that mirrors it. Exporting and importing carry
// a password or a file, so they are made on the page only.
public static class SnapshotChanges
{
    public static Refusal Busy { get; } = new("snapshot.busy", "A snapshot is being written or read already; try again in a few seconds.");

    public static async Task<Reply> CancelAsync(InstallationSnapshot snapshot, AuditLog audit, AuditActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(audit);

        using IDisposable? turn = snapshot.TryTakeTurn();
        if (turn is null)
        {
            return Reply.No(Busy, StatusCodes.Status409Conflict);
        }

        // Asked first, since the log must not say a snapshot was discarded
        // when none was there.
        if (!snapshot.IsPending)
        {
            return Reply.No(new Refusal("snapshot.nothingPending", "No snapshot is waiting to be restored."), StatusCodes.Status409Conflict);
        }

        await audit.RecordAsync(
            new AuditRecord(AuditAction.SnapshotRestoreCancelled, actor),
            () =>
            {
                snapshot.CancelPending();
                return Task.CompletedTask;
            },
            ct);
        return Reply.NoContent;
    }
}
