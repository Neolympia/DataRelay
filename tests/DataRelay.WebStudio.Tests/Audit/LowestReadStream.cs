namespace DataRelay.WebStudio.Tests.Audit;

// A stream in memory that remembers the lowest byte any read started at, so
// a test can tell how much of it a reader went through.
internal sealed class LowestReadStream(byte[] content) : MemoryStream(content)
{
    public long LowestRead { get; private set; } = long.MaxValue;

    public override int Read(byte[] buffer, int offset, int count)
    {
        Seen();
        return base.Read(buffer, offset, count);
    }

    public override int Read(Span<byte> buffer)
    {
        Seen();
        return base.Read(buffer);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Seen();
        return base.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Seen();
        return base.ReadAsync(buffer, offset, count, cancellationToken);
    }

    private void Seen() => LowestRead = Math.Min(LowestRead, Position);
}
