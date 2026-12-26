namespace DataRelay.WebStudio.Snapshot;

// What a start did about a snapshot waiting to be restored.
public enum RestoreOutcome
{
    NothingWaiting,
    Restored,

    // It will not open: damaged, out of reach, or the key changed since it was
    // put aside. The data folder stays, and the page offers to discard it.
    Unreadable,

    // Four eyes were turned on after somebody who may not turn them off put it
    // aside: the data folder stays, and the snapshot is gone.
    Discarded,
}
