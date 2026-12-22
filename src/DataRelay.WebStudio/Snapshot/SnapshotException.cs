namespace DataRelay.WebStudio.Snapshot;

public sealed class SnapshotException(SnapshotRefusal refusal, Exception? inner = null)
    : Exception($"The snapshot file was refused: {refusal}.", inner)
{
    public SnapshotRefusal Refusal { get; } = refusal;
}
