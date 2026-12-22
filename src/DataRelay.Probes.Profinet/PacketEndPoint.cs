using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace DataRelay.Probes.Profinet;

// A network and a type of frame as AF_PACKET names them: sockaddr_ll, whose
// other fields a bind does not read.
internal sealed class PacketEndPoint(int interfaceIndex, ushort etherType) : EndPoint
{
    private const int Bytes = 20;

    public override AddressFamily AddressFamily => AddressFamily.Packet;

    public override SocketAddress Serialize()
    {
        var address = new SocketAddress(AddressFamily, Bytes);
        Span<byte> fields = address.Buffer.Span;
        BinaryPrimitives.WriteUInt16BigEndian(fields[2..], etherType);
        BitConverter.TryWriteBytes(fields[4..], interfaceIndex);
        return address;
    }
}
