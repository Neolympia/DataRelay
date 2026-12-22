using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet.Tests;

// A network for the probe's tests: it hands over, for the request sent, the
// frames given, then keeps silent, or fails.
internal sealed class TestFrames(Func<byte[], IEnumerable<byte[]>> answers, bool fails = false, bool opens = true) : IFrameAccess, IFrameChannel
{
    private IEnumerator<byte[]>? _frames;

    public bool Disposed { get; private set; }

    public ProbeObstacle? Obstacle() => null;

    public IFrameChannel? Open(ProbeLink link) => opens ? this : null;

    public void Send(byte[] frame) => _frames = answers(frame).GetEnumerator();

    public async ValueTask<int> ReceiveAsync(byte[] buffer, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_frames!.MoveNext())
        {
            _frames.Current.CopyTo(buffer, 0);
            return _frames.Current.Length;
        }

        if (fails)
        {
            throw new IOException("The network is down.");
        }

        await Task.Delay(Timeout.Infinite, ct);
        return 0;
    }

    public void Dispose()
    {
        _frames?.Dispose();
        Disposed = true;
    }
}
