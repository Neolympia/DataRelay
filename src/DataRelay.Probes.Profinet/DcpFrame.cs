using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;

namespace DataRelay.Probes.Profinet;

// The two frames of a DCP Identify (IEC 61158-6-10): the request to every
// device on the cable, and an answer, read from bytes that came off the
// network: every length is checked against what is left before anything is
// read, so a truncated or hostile frame is no answer and never a read past
// its end.
internal static class DcpFrame
{
    public const ushort EtherType = 0x8892;

    // The largest Ethernet frame, a VLAN tag included.
    public const int MostBytes = 1518;

    // How long devices may spread their answers over, in units of 10 ms: the
    // request asks them not to answer all at once.
    public const ushort ResponseDelayFactor = 0x0080;

    public const int MacBytes = 6;

    private const int EtherTypeAt = 2 * MacBytes;
    private const int HeaderBytes = EtherTypeAt + 2;
    private const int DcpBytes = 12;
    private const int BlockBytes = 4;
    private const int InfoBytes = 2;
    private const int LeastFrameBytes = 60;

    private const ushort VlanType = 0x8100;
    private const int VlanBytes = 4;

    private const ushort IdentifyRequest = 0xFEFE;
    private const ushort IdentifyResponse = 0xFEFF;
    private const byte Identify = 5;
    private const byte Request = 0;
    private const byte ResponseSuccess = 1;

    // IEC 61158-6-10: a name of station has at most 240 characters.
    private const int MostText = 240;

    private static ReadOnlySpan<byte> Multicast => [0x01, 0x0E, 0xCF, 0x00, 0x00, 0x00];

    public static byte[] IdentifyAll(PhysicalAddress source, uint id)
    {
        byte[] frame = new byte[LeastFrameBytes];
        Multicast.CopyTo(frame);
        source.GetAddressBytes().CopyTo(frame, MacBytes);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(EtherTypeAt), EtherType);
        Span<byte> dcp = frame.AsSpan(HeaderBytes);
        BinaryPrimitives.WriteUInt16BigEndian(dcp, IdentifyRequest);
        dcp[2] = Identify;
        dcp[3] = Request;
        BinaryPrimitives.WriteUInt32BigEndian(dcp[4..], id);
        BinaryPrimitives.WriteUInt16BigEndian(dcp[8..], ResponseDelayFactor);
        BinaryPrimitives.WriteUInt16BigEndian(dcp[10..], BlockBytes);
        // The one block: the selector of every device, with nothing in it.
        dcp[DcpBytes] = 0xFF;
        dcp[DcpBytes + 1] = 0xFF;
        return frame;
    }

    // The answer a frame is to the request of this id sent from this MAC;
    // null for any other frame, malformed ones included.
    public static DcpAnswer? Answer(ReadOnlySpan<byte> frame, PhysicalAddress own, uint id)
    {
        if (frame.Length < HeaderBytes || !frame[..MacBytes].SequenceEqual(own.GetAddressBytes()))
        {
            return null;
        }

        ReadOnlySpan<byte> typed = frame[EtherTypeAt..];
        if (BinaryPrimitives.ReadUInt16BigEndian(typed) == VlanType)
        {
            // PROFINET sends with a priority tag, which some adapters leave.
            typed = typed.Length < VlanBytes + 2 ? [] : typed[VlanBytes..];
        }

        if (typed.Length < 2 + DcpBytes || BinaryPrimitives.ReadUInt16BigEndian(typed) != EtherType)
        {
            return null;
        }

        ReadOnlySpan<byte> dcp = typed[2..];
        int length = BinaryPrimitives.ReadUInt16BigEndian(dcp[10..]);
        if (BinaryPrimitives.ReadUInt16BigEndian(dcp) != IdentifyResponse
            || dcp[2] != Identify
            || dcp[3] != ResponseSuccess
            || BinaryPrimitives.ReadUInt32BigEndian(dcp[4..]) != id
            || length > dcp.Length - DcpBytes)
        {
            return null;
        }

        return Blocks(dcp.Slice(DcpBytes, length), new PhysicalAddress(frame.Slice(MacBytes, MacBytes).ToArray()));
    }

    private static DcpAnswer? Blocks(ReadOnlySpan<byte> rest, PhysicalAddress mac)
    {
        var device = new ProfinetDevice(null, null, null, null);
        IPAddress? address = null;
        while (rest.Length >= BlockBytes)
        {
            int size = BinaryPrimitives.ReadUInt16BigEndian(rest[2..]);
            if (size > rest.Length - BlockBytes)
            {
                return null;
            }

            // Every block of an answer starts with two bytes of its state.
            ReadOnlySpan<byte> data = size < InfoBytes ? [] : rest.Slice(BlockBytes + InfoBytes, size - InfoBytes);
            switch (rest[0], rest[1])
            {
                case (1, 2) when data.Length >= 4:
                    address = new IPAddress(data[..4]) is var said && said.Equals(IPAddress.Any) ? null : said;
                    break;
                case (2, 1):
                    device = device with { StationType = Text(data) };
                    break;
                case (2, 2):
                    device = device with { StationName = Text(data) };
                    break;
                case (2, 3) when data.Length >= 4:
                    device = device with
                    {
                        Vendor = BinaryPrimitives.ReadUInt16BigEndian(data),
                        Device = BinaryPrimitives.ReadUInt16BigEndian(data[2..]),
                    };
                    break;
                default:
                    break;
            }

            // Blocks start on even bytes; the last may have no filler.
            rest = rest[Math.Min(rest.Length, BlockBytes + size + (size % 2))..];
        }

        return new DcpAnswer(device, mac, address);
    }

    // A text as a device says it; anything but visible ASCII could not be
    // one and is not shown.
    private static string? Text(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> text = data.Trim((byte)0);
        return text.IsEmpty || text.Length > MostText || text.ContainsAnyExceptInRange((byte)' ', (byte)'~')
            ? null
            : Encoding.ASCII.GetString(text);
    }
}
