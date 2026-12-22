using System.Net.Sockets;

namespace DataRelay.Probes.Profinet;

internal sealed class PacketSocketChannel(Socket socket) : IFrameChannel
{
    public void Send(byte[] frame)
    {
        try
        {
            socket.Send(frame);
        }
        catch (SocketException failed)
        {
            throw new IOException(failed.Message, failed);
        }
    }

    public async ValueTask<int> ReceiveAsync(byte[] buffer, CancellationToken ct)
    {
        try
        {
            return await socket.ReceiveAsync(buffer, SocketFlags.None, ct);
        }
        catch (SocketException failed)
        {
            throw new IOException(failed.Message, failed);
        }
    }

    public void Dispose() => socket.Dispose();
}
