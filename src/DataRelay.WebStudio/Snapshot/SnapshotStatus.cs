namespace DataRelay.WebStudio.Snapshot;

// What the page shows about the snapshot. SnapshotDue says a new one is
// needed: none was made here, or the data folder changed since.
// KeyCopyDue tells whoever may take only snapshots that on another computer,
// or once the key is lost, one also needs the key copy, which holds the data
// key the snapshot never does.
// Computer is this machine's name, one of the words a password may not hold,
// so the page can tick that rule off as the server judges it.
public sealed record SnapshotStatus(
    DateTimeOffset? LastSnapshot,
    bool SnapshotDue,
    bool KeyWorks,
    SnapshotSummary? Pending,
    bool PendingUnreadable,
    bool KeyCopyDue,
    string Computer);
