using System.Globalization;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// The snapshot as the page asks for it. Writing or reading one under a
// password costs seconds of key derivation, so one runs at a time and
// another asked meanwhile is turned away rather than queued.
public sealed class InstallationSnapshot(SnapshotPlace place, SnapshotFile file, DataSeal seal, TimeProvider clock) : IDisposable
{
    // What DataRelay would write and read: a station is a few kilobytes, so
    // this holds thousands; the limit is on the request that brings one back.
    public const int MaxFileBytes = 48 * 1024 * 1024;

    // A file held open for a moment, by an antivirus or a backup agent, is
    // tried this many times, BetweenAttempts apart, before the snapshot is
    // refused; not a setting.
    internal const int ReadAttempts = 10;

    internal static readonly TimeSpan BetweenAttempts = TimeSpan.FromMilliseconds(300);

    private readonly OneAtATime _turn = new();

    public bool KeyWorks => seal.CanSeal;

    public void Dispose() => _turn.Dispose();

    // Null when a snapshot is being written or read already.
    public IDisposable? TryTakeTurn() => _turn.TryTake();

    // A folder that will not be listed now makes a snapshot due, without
    // waiting: the page asks often, and a snapshot made then waits for it.
    public SnapshotStatus Status(bool keyCopyDue)
    {
        string? now = null;
        if (KeyWorks)
        {
            try
            {
                now = place.Folders.Stamp();
            }
            catch (SnapshotUnreadableException)
            {
            }
        }

        LastSnapshot.Made? last = place.Last.Read();
        (SealedState state, PendingRestore.Waiting? waiting) = place.Pending.Read();
        return new SnapshotStatus(
            last?.At,
            now is null || last is null || last.Stamp != now,
            KeyWorks,
            waiting is null ? null : place.Folders.Summarize(waiting.Content),
            state == SealedState.Unreadable,
            keyCopyDue,
            Environment.MachineName);
    }

    // Throws SnapshotUnreadableException for a file that stays unreadable
    // through every attempt. The stamp is taken first: a file changed while
    // the snapshot is read then asks for one more, never for one fewer.
    public async Task<(SnapshotContent Content, string Stamp)> CollectAsync(CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                string stamp = place.Folders.Stamp();
                return (Collect(), stamp);
            }
            catch (SnapshotUnreadableException) when (attempt < ReadAttempts)
            {
                await Task.Delay(BetweenAttempts, clock, ct);
            }
        }
    }

    public SnapshotSummary Summarize(SnapshotContent content) => place.Folders.Summarize(content);

    public byte[] Write(SnapshotContent content, Secret? password) => file.Write(content, password);

    // Whether an import would take it: a snapshot no computer could restore
    // is found out here rather than the day it is needed.
    public bool CanComeBack(SnapshotContent content) => place.CanBeRestored(content, null);

    // The snapshot counts as made once written, before the browser has saved
    // it: the server cannot see a download finish.
    public void Made(string stamp) => place.Last.Save(stamp, clock.GetUtcNow());

    public SnapshotContent Read(byte[] bytes, Secret? password) => Restorable(file.Read(bytes, password), null);

    // As Read, under the key of a key copy that is not in use yet.
    public SnapshotContent ReadUnder(byte[] key, byte[] bytes, Secret? password) => Restorable(file.ReadUnder(key, bytes, password), key);

    private SnapshotContent Restorable(SnapshotContent content, byte[]? key) =>
        place.CanBeRestored(content, key) ? content : throw new SnapshotException(SnapshotRefusal.NotRestorable);

    // A restore puts stations online that nobody approved, and brings back
    // accounts with the passwords they had: with four eyes on it is only for
    // whoever may turn them off.
    public bool MayRestore(Role restorer) => place.LetsRestore(restorer);

    public void PutAside(SnapshotContent content, string? by, Role restorer) => place.Pending.Put(content, by, restorer, clock.GetUtcNow());

    public bool IsPending => place.Pending.IsWaiting;

    public void CancelPending() => place.Pending.Cancel();

    // Which machine and which day, so snapshots of several kept side by side
    // are told apart.
    public string FileName() => string.Create(CultureInfo.InvariantCulture, $"DataRelay-{Environment.MachineName}-{clock.GetUtcNow():yyyy-MM-dd}.drsnapshot");

    private SnapshotContent Collect() => place.Folders.Collect(Environment.MachineName, clock.GetUtcNow());
}
