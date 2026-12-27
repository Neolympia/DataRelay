using System.Globalization;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Snapshot;

// Puts a waiting snapshot in place, before anything reads the data folder.
// The entry goes in the log first, as with every change, and the snapshot is
// discarded last: a start cut short finds it still waiting and does it all
// again, which also means one more entry. Whoever asked for it is named in
// the entry, since at this point nobody is signed in. Every session signed in
// before it is closed: the accounts come back with their stamps of before,
// which would reopen the sessions a password or role changed since had ended.
// keepSlotsOf leaves the data key's slots to the accounts named alone: one
// left to somebody the restore removes, demotes or gives another password
// would go on unlocking the plant. When no slot would be left they all stay,
// until the first administrator to sign in (AdministratorSlots). It comes
// before the accounts change, which tell whose slots those are, so a start cut
// short comes to the same names.
public static class SnapshotRestore
{
    public static async Task<RestoreOutcome> ApplyPendingAsync(
        SnapshotPlace place, Func<AuditLog> openLog, Action<IReadOnlyCollection<string>> keepSlotsOf, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(openLog);
        ArgumentNullException.ThrowIfNull(keepSlotsOf);
        ArgumentNullException.ThrowIfNull(clock);

        (SealedState state, PendingRestore.Waiting? waiting) = place.Pending.Read();
        if (state == SealedState.Absent)
        {
            return RestoreOutcome.NothingWaiting;
        }

        if (waiting is null)
        {
            return RestoreOutcome.Unreadable;
        }

        using AuditLog log = openLog();
        SnapshotContent content = waiting.Content;
        string asked = string.Create(CultureInfo.InvariantCulture, $"Asked by {waiting.By ?? "an unnamed account"}, as {waiting.Restorer}, at {waiting.At:u}");
        var itself = new AuditActor(null, AuditActor.DataRelay, null);

        // Asked again here, since four eyes may have been turned on after the
        // snapshot was put aside, and are read before it replaces them.
        if (!place.LetsRestore(waiting.Restorer))
        {
            await log.RecordAsync(
                new AuditRecord(AuditAction.SnapshotRestoreCancelled, itself, Detail: $"{asked}; four eyes are on now, and only an Owner restores with them"),
                () =>
                {
                    place.Pending.Cancel();
                    return Task.CompletedTask;
                },
                ct);
            return RestoreOutcome.Discarded;
        }

        await log.RecordAsync(
            new AuditRecord(AuditAction.SnapshotRestored, itself, Detail: $"{asked}: {place.Folders.Summarize(content).Detail()}; {place.Folders.Differences(content, waiting.Restorer)}"),
            () =>
            {
                place.Sessions(clock).CloseAll();
                keepSlotsOf(place.Folders.KeepingTheirSlot(content, waiting.Restorer));
                place.Folders.ReplaceWith(content, waiting.Restorer);
                place.Last.Save(place.Folders.Stamp(), clock.GetUtcNow());
                place.Pending.Cancel();
                return Task.CompletedTask;
            },
            ct);
        return RestoreOutcome.Restored;
    }
}
