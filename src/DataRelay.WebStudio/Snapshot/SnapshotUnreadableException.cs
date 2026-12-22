namespace DataRelay.WebStudio.Snapshot;

// A file a snapshot takes that is there but will not be read: held open by
// another program, or out of the reach of the account DataRelay runs as.
public sealed class SnapshotUnreadableException(string file, Exception inner)
    : Exception($"{file} could not be read: {inner.Message}", inner)
{
    public string File { get; } = file;
}
