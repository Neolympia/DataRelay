namespace DataRelay.WebStudio.Snapshot;

// One file of a snapshot: the part it belongs to, its path in the part's
// folder with '/' between folders, and its bytes as they stood on the disk,
// sealed ones still sealed.
public sealed class SnapshotEntry
{
    public required string Part { get; init; }

    public required string Path { get; init; }

    public required byte[] Content { get; init; }
}
