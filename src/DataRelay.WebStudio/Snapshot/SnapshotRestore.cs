using System.Globalization;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// Puts a waiting snapshot in place, before anything reads the data folder.
// The entry goes in the log first, as with every change, and the snapshot is
// discarded last: a start cut short finds it still waiting and does it all
// again, which also means one more entry. Whoever asked for it is named in
// the entry, since at this point nobody is signed in. Every session signed in
// before it is closed: the accounts come back with their stamps of before,
// which would reopen the sessions a password or role changed since had ended.
// The data key's slots are left only to the accounts the restore keeps: one
// left to somebody the restore removes, demotes or gives another password
// would go on unlocking the plant. When no slot would be left they all stay,
// until the first administrator to sign in (AdministratorSlots). It comes
// before the accounts change, which tell whose slots those are, so a start cut
// short comes to the same names; one stopped before the accounts changed puts
// the slots back, since whoever unlocks the next start is an administrator of
// now.
public static class SnapshotRestore
{
    public static async Task<RestoreOutcome> ApplyPendingAsync(
        SnapshotPlace place, Func<AuditLog> openLog, RestoredSlots slots, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(openLog);
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(clock);

        (SealedState state, PendingRestore.Waiting? waiting) = await place.Pending.ReadAtStartAsync(clock, ct);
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

        IReadOnlyList<string> keeping = place.Folders.KeepingTheirSlot(content, waiting.Restorer);
        await log.RecordAsync(
            new AuditRecord(AuditAction.SnapshotRestored, itself, Detail: $"{asked}: {place.Folders.Summarize(content).Detail()}; {place.Folders.Differences(content, waiting.Restorer)}{(slots.On ? SlotsLeft(keeping) : string.Empty)}"),
            () =>
            {
                place.Sessions(clock).CloseAll();
                byte[]? accounts = place.Folders.AccountsFile();
                Action putBack = slots.LeaveOnlyTo(keeping);
                try
                {
                    place.Folders.ReplaceWith(content, waiting.Restorer);
                }
                catch when (accounts is not null && place.Folders.AccountsFile() is { } still && still.AsSpan().SequenceEqual(accounts))
                {
                    putBack();
                    throw;
                }

                place.Last.Save(place.Folders.Stamp(), clock.GetUtcNow());
                place.Pending.Cancel();
                return Task.CompletedTask;
            },
            ct);
        return RestoreOutcome.Restored;
    }

    private static string SlotsLeft(IReadOnlyList<string> keeping) =>
        keeping.Count == 0
            ? "; every key password stays until an administrator signs in, since no account keeps its own"
            : $"; key passwords stay only to {string.Join(", ", keeping.Select(GivenName.Quoted))}, or to everybody if none of these has one";
}
