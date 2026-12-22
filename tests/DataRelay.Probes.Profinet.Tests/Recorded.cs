using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet.Tests;

// What devices answered, as recorded: a 1515F to an Identify All on its
// cable, with the MACs and the addresses replaced by others of the same
// length, and the test bench to the two calls of a lookup, the entry and the
// end, with the address in its handle and the name in its annotation
// replaced, and the activity and the sequence by those asked.
internal static class Recorded
{
    public const uint Id = 0x44524C59;

    public static readonly PhysicalAddress Own = PhysicalAddress.Parse("020000000001");

    public static readonly ProbeLink Link = new("test", Own, IPAddress.Parse("10.0.5.1"), System.Net.IPNetwork.Parse("10.0.5.0/24"));

    private const int IdAt = 18;
    private const int ActivityAt = 40;
    private const int SequenceAt = 64;

    public static byte[] Answer(uint id = Id)
    {
        byte[] frame = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Recordings", "cpu-1515f-identify.bin"));
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(IdAt), id);
        return frame;
    }

    public static byte[] Lookup(Guid activity, uint sequence, bool entry = true)
    {
        byte[] data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Recordings", entry ? "bench-lookup-entry.bin" : "bench-lookup-end.bin"));
        activity.TryWriteBytes(data.AsSpan(ActivityAt));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(SequenceAt), sequence);
        return data;
    }

    public static Guid ActivityOf(byte[] request) => new(request.AsSpan(ActivityAt, 16));

    public static uint SequenceOf(byte[] request) => BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(SequenceAt));

    public static uint IdOf(byte[] request) => BinaryPrimitives.ReadUInt32BigEndian(request.AsSpan(IdAt));
}
