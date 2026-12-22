using System.Buffers.Binary;
using System.Text;

namespace DataRelay.Probes.Profinet;

// The two packets of a lookup in PROFINET CM's endpoint mapper (IEC
// 61158-6-10, over connectionless DCE/RPC): the request for one entry, and
// the answer. The answer is read from bytes that came off the network, so
// whatever is short, long or of another call is no answer, and never a read
// past its end.
internal static class CmMessage
{
    public const int Port = 34964;

    // An answer of one entry fits well within this.
    public const int MostBytes = 1500;

    private const int HeaderBytes = 80;
    private const int HandleBytes = 20;
    private const int RequestBytes = 76;
    private const int GuidBytes = 16;

    private const byte Version = 4;
    private const byte RequestType = 0;
    private const byte ResponseType = 2;
    private const byte Idempotent = 0x20;
    private const byte LittleEndian = 0x10;
    private const uint InterfaceVersion = 3;
    private const byte Lookup = 2;

    private const int TypeAt = 1;
    private const int FlagsAt = 2;
    private const int RepresentationAt = 4;
    private const int InterfaceAt = 24;
    private const int ActivityAt = 40;
    private const int InterfaceVersionAt = 60;
    private const int SequenceAt = 64;
    private const int OperationAt = 68;
    private const int HintsAt = 70;
    private const int LengthAt = 74;

    // The body of an answer: the handle, how many entries, the array's three
    // sizes, the entry's object and its tower's reference, the annotation's
    // offset and length, and the annotation.
    private const int EntriesAt = HandleBytes;
    private const int AnnotationLengthAt = HandleBytes + 40;
    private const int AnnotationAt = AnnotationLengthAt + 4;

    // IEC 61158-6-10: the kind of device, its order number, its hardware and
    // its firmware, each of a fixed width with a blank between two.
    private const int KindBytes = 25;
    private const int OrderAt = KindBytes + 1;
    private const int OrderBytes = 20;
    private const int FirmwareAt = OrderAt + OrderBytes + 1 + 5 + 1;
    private const int FirmwarePartBytes = 3;
    private const int AnnotationBytes = FirmwareAt + 1 + (3 * FirmwarePartBytes);

    private static readonly Guid EndpointMapper = new("e1af8308-5d1f-11c9-91a4-08002b14a0fa");

    public static byte[] Request(Guid activity, uint sequence, CmHandle handle)
    {
        byte[] data = new byte[HeaderBytes + RequestBytes];
        data[0] = Version;
        data[TypeAt] = RequestType;
        data[FlagsAt] = Idempotent;
        data[RepresentationAt] = LittleEndian;
        EndpointMapper.TryWriteBytes(data.AsSpan(InterfaceAt));
        activity.TryWriteBytes(data.AsSpan(ActivityAt));
        Put(InterfaceVersionAt, InterfaceVersion);
        Put(SequenceAt, sequence);
        data[OperationAt] = Lookup;
        // Neither an interface nor an activity is hinted at.
        data.AsSpan(HintsAt, 4).Fill(0xFF);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(LengthAt), RequestBytes);

        Put(HeaderBytes + 4, 1); // a reference to a nil object
        Put(HeaderBytes + 24, 2); // a reference to a nil interface
        Put(HeaderBytes + 48, 1); // of any version
        Put(HeaderBytes + 52, handle.Attributes);
        handle.Id.TryWriteBytes(data.AsSpan(HeaderBytes + 56));
        Put(HeaderBytes + 72, 1); // one entry
        return data;

        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), value);
    }

    // The answer a packet is to this call; null for any other packet.
    public static CmAnswer? Answer(ReadOnlySpan<byte> data, Guid activity, uint sequence)
    {
        if (data.Length < HeaderBytes + EntriesAt + 4 || data[0] != Version || data[TypeAt] != ResponseType)
        {
            return null;
        }

        // Each side writes in the byte order of its own.
        bool little = (data[RepresentationAt] & LittleEndian) != 0;
        int length = little
            ? BinaryPrimitives.ReadUInt16LittleEndian(data[LengthAt..])
            : BinaryPrimitives.ReadUInt16BigEndian(data[LengthAt..]);
        if (new Guid(data.Slice(ActivityAt, GuidBytes), !little) != activity
            || UInt32(data[SequenceAt..], little) != sequence
            || length < EntriesAt + 4
            || length > data.Length - HeaderBytes)
        {
            return null;
        }

        ReadOnlySpan<byte> body = data.Slice(HeaderBytes, length);
        var handle = new CmHandle(UInt32(body, little), new Guid(body.Slice(4, GuidBytes), !little));
        return UInt32(body[EntriesAt..], little) == 0
            ? new CmAnswer(CmHandle.None, null)
            : new CmAnswer(handle, Device(body, little));
    }

    private static ProfinetDevice? Device(ReadOnlySpan<byte> body, bool little)
    {
        if (body.Length < AnnotationAt)
        {
            return null;
        }

        uint length = UInt32(body[AnnotationLengthAt..], little);
        if (length < AnnotationBytes || length > body.Length - AnnotationAt)
        {
            return null;
        }

        ReadOnlySpan<byte> annotation = body.Slice(AnnotationAt, AnnotationBytes);
        return annotation.ContainsAnyExceptInRange((byte)' ', (byte)'~')
            ? null
            : new ProfinetDevice(null, null, Text(annotation[..KindBytes]), null, Text(annotation.Slice(OrderAt, OrderBytes)), Firmware(annotation[FirmwareAt..]));
    }

    // "V  4  0  0" as "V4.0.0".
    private static string? Firmware(ReadOnlySpan<byte> field)
    {
        string?[] parts =
        [
            Text(field.Slice(1, FirmwarePartBytes)),
            Text(field.Slice(1 + FirmwarePartBytes, FirmwarePartBytes)),
            Text(field.Slice(1 + (2 * FirmwarePartBytes), FirmwarePartBytes)),
        ];
        return parts.Contains(null) ? null : Text(field[..1]) + string.Join('.', parts);
    }

    private static string? Text(ReadOnlySpan<byte> field)
    {
        ReadOnlySpan<byte> text = field.Trim((byte)' ');
        return text.IsEmpty ? null : Encoding.ASCII.GetString(text);
    }

    private static uint UInt32(ReadOnlySpan<byte> data, bool little) => little
        ? BinaryPrimitives.ReadUInt32LittleEndian(data)
        : BinaryPrimitives.ReadUInt32BigEndian(data);
}
