using System.Net.NetworkInformation;
using System.Net.Sockets;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// Frames on Linux: an AF_PACKET socket, which the system allows only with
// CAP_NET_RAW.
internal sealed class PacketSocketAccess : IFrameAccess
{
    public ProbeObstacle? Obstacle()
    {
        try
        {
            using Socket socket = Create();
            return null;
        }
        catch (SocketException)
        {
            return FrameAccess.RawSocketsRefused;
        }
    }

    public IFrameChannel? Open(ProbeLink link)
    {
        Socket? socket = null;
        try
        {
            NetworkInterface? network = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(each => each.Id == link.Interface);
            if (network?.GetIPProperties().GetIPv4Properties() is not { } ipv4)
            {
                return null;
            }

            socket = Create();
            socket.Bind(new PacketEndPoint(ipv4.Index, DcpFrame.EtherType));
            var channel = new PacketSocketChannel(socket);
            socket = null;
            return channel;
        }
        catch (Exception refused) when (refused is SocketException or NetworkInformationException)
        {
            return null;
        }
        finally
        {
            socket?.Dispose();
        }
    }

    // With no protocol it receives nothing until it is bound, so no frame of
    // another network comes in first.
    private static Socket Create() => new(AddressFamily.Packet, SocketType.Raw, ProtocolType.Unspecified);
}
