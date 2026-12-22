using System.Runtime.InteropServices;

namespace DataRelay.Probes.Profinet;

internal sealed class NpcapChannel(NpcapLibrary npcap, IntPtr capture) : IFrameChannel
{
    // pcap_pkthdr begins with a timeval, two 32-bit numbers on Windows; then
    // how many bytes were captured.
    private const int CapturedLengthAt = 8;

    private const int OneFrame = 1;
    private const int NoFrameYet = 0;

    public void Send(byte[] frame)
    {
        if (npcap.SendPacket(capture, frame, frame.Length) != 0)
        {
            throw new IOException("Npcap did not send the frame.");
        }
    }

    // Npcap only waits by blocking, a short wait at a time, so the
    // cancellation is seen between two.
    public ValueTask<int> ReceiveAsync(byte[] buffer, CancellationToken ct) => new(Task.Run(() => Receive(buffer, ct), ct));

    public void Dispose() => npcap.Close(capture);

    private int Receive(byte[] buffer, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            switch (npcap.NextPacket(capture, out IntPtr header, out IntPtr data))
            {
                case OneFrame:
                    int length = Math.Min(Marshal.ReadInt32(header, CapturedLengthAt), buffer.Length);
                    Marshal.Copy(data, buffer, 0, length);
                    return length;
                case NoFrameYet:
                    break;
                default:
                    throw new IOException("Npcap stopped capturing.");
            }
        }
    }
}
