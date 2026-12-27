namespace DataRelay.WebStudio.Snapshot;

// The files a snapshot takes are together more than one can bring back.
public sealed class SnapshotTooLargeException() : Exception("The data folder is larger than a snapshot can bring back.");
