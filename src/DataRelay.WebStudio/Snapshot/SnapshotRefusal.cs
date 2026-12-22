namespace DataRelay.WebStudio.Snapshot;

// Why a snapshot file was not taken. A key that does not open it cannot be
// told from a file altered after it was sealed, so both are OtherKey.
public enum SnapshotRefusal
{
    Damaged,
    PasswordNeeded,
    PasswordMismatch,
    OtherKey,
    NotRestorable,
}
