namespace DataRelay.Probes.Profinet;

// One network's frames, received from the moment it is open. A network that
// fails comes out as an IOException, a cancellation as one; nothing may be
// in flight when it is disposed.
internal interface IFrameChannel : IDisposable
{
    void Send(byte[] frame);

    // The size of the next frame, put in the buffer up to its length.
    ValueTask<int> ReceiveAsync(byte[] buffer, CancellationToken ct);
}
