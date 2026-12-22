using System.Buffers.Binary;
using System.Text;
using CsCheck;
using Xunit;

namespace DataRelay.Probes.Profinet.Tests;

// The packets of a lookup in PROFINET CM's endpoint mapper, against the test
// bench's recorded answers.
public sealed class CmMessageTests
{
    private const int BodyAt = 80;
    private const int AnnotationLengthAt = BodyAt + 60;
    private const int AnnotationAt = BodyAt + 64;

    private static readonly Guid Activity = new("359cb336-b0f1-aa7a-335a-8307d62a59a8");

    // A request is byte for byte the one the recorded answer is to, the
    // handle of an earlier answer included. Risk: a request that devices
    // drop in silence, every PLC missing.
    [Fact]
    public void Request_IsTheOneRecorded()
    {
        CmHandle handle = CmMessage.Answer(Recorded.Lookup(Activity, 0), Activity, 0)!.Next;

        string first = "04002000100000000000000000000000" + "00000000000000000883AFE11F5DC911" + "91A408002B14A0FA36B39C35F1B07AAA"
            + "335A8307D62A59A80000000003000000" + "000000000200FFFFFFFF4C0000000000" + "00000000010000000000000000000000"
            + "00000000000000000200000000000000" + "00000000000000000000000000000000" + "01000000000000000000000000000000" + "000000000000000001000000";
        string second = first.Replace("0300000000000000" + "0200FFFF", "0300000001000000" + "0200FFFF", StringComparison.Ordinal)
            [..(2 * 132)] + "00000000" + "9AC1757D2C030010B1D8020A00050100" + "01000000";

        Assert.Equal(first, Convert.ToHexString(CmMessage.Request(Activity, 0, CmHandle.None)));
        Assert.Equal(second, Convert.ToHexString(CmMessage.Request(Activity, 1, handle)));
    }

    // An entry says the kind of device, its order number and its firmware,
    // and where the next entry is; the end says neither. Risk: a PLC shown
    // with the wrong order number, or a lookup that never ends.
    [Fact]
    public void Answer_ReadsTheRecordedEntryAndTheEnd()
    {
        CmAnswer entry = CmMessage.Answer(Recorded.Lookup(Activity, 0), Activity, 0)!;

        Assert.Equal(new ProfinetDevice(null, null, "S7-1500 (BENCH)", null, "6ES7 516-3AP03-0AB0", "V4.0.0"), entry.Device);
        Assert.NotEqual(CmHandle.None, entry.Next);
        Assert.Equal(new CmAnswer(CmHandle.None, null), CmMessage.Answer(Recorded.Lookup(Activity, 1, entry: false), Activity, 1));
    }

    // The device's byte order is its own: the same answer written the other
    // way round reads the same. Risk: a device of another order never found.
    [Fact]
    public void Answer_ReadsEitherByteOrder()
    {
        byte[] data = Recorded.Lookup(Activity, 7);
        CmAnswer? little = CmMessage.Answer(data, Activity, 7);
        data[4] = 0;
        foreach (int at in new[] { 64, BodyAt, BodyAt + 20, AnnotationLengthAt })
        {
            data.AsSpan(at, 4).Reverse();
        }

        data.AsSpan(74, 2).Reverse();
        foreach (int at in new[] { 40, BodyAt + 4 })
        {
            data.AsSpan(at, 4).Reverse();
            data.AsSpan(at + 4, 2).Reverse();
            data.AsSpan(at + 6, 2).Reverse();
        }

        Assert.NotNull(little);
        Assert.Equal(little, CmMessage.Answer(data, Activity, 7));
    }

    // Only the answer to the call asked is one: another activity, another
    // sequence or another type of packet is not. Risk: a late answer, or one
    // meant for another program, taken for this one's.
    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 4)]
    [InlineData(40, 0)]
    [InlineData(64, 1)]
    public void Answer_IsToTheCallAsked(int at, byte value)
    {
        byte[] data = Recorded.Lookup(Activity, 0);
        data[at] = value;

        Assert.Null(CmMessage.Answer(data, Activity, 0));
    }

    // An answer cut anywhere, or with any of its bytes changed, is read
    // without an error. Risk: a broken or hostile packet stopping a search.
    [Fact]
    public void Answer_ReadsAnyBytes()
    {
        byte[] whole = Recorded.Lookup(Activity, 0);
        for (int length = 0; length < whole.Length; length++)
        {
            Assert.Null(CmMessage.Answer(whole.AsSpan(0, length), Activity, 0));
        }

        for (int at = 0; at < whole.Length; at++)
        {
            foreach (byte value in new byte[] { 0x00, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = [.. whole];
                changed[at] = value;
                CmMessage.Answer(changed, Activity, 0);
            }
        }
    }

    // Whatever a packet holds, a recorded answer with a few edits or bytes
    // of no answer at all, reading it gives no answer or one whose texts are
    // visible ASCII of at most 240 characters, and never an exception. Risk:
    // a hostile packet stopping a search, or a text of its choosing shown.
    [Fact]
    public void Answer_ToAnyPacket_IsNoneOrVisibleText()
    {
        ByteFuzz.Edited(Recorded.Lookup(Activity, 0), Recorded.Lookup(Activity, 0, entry: false)).Sample(packet =>
        {
            CmAnswer? answer = CmMessage.Answer(packet, Activity, 0);

            Assert.All([answer?.Device?.StationType, answer?.Device?.OrderNumber, answer?.Device?.Firmware], DeviceTexts.AssertShown);
        }, iter: 20_000);
    }

    // Lengths are held to what is there: a body shorter than an entry, an
    // annotation longer than the body or shorter than the standard's, gives
    // an entry that does not say who the device is. Risk: what lies beyond
    // the answer shown as a device's name.
    [Theory]
    [InlineData(74, 40)]
    [InlineData(AnnotationLengthAt, 0xFFFFFFFF)]
    [InlineData(AnnotationLengthAt, 0x7FFFFFFF)]
    [InlineData(AnnotationLengthAt, 10)]
    public void Answer_HoldsLengthsToTheBody(int at, uint length)
    {
        byte[] data = Recorded.Lookup(Activity, 0);
        if (at == AnnotationLengthAt)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), length);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)length);
        }

        CmAnswer? answer = CmMessage.Answer(data, Activity, 0);

        Assert.NotNull(answer);
        Assert.Null(answer.Device);
    }

    // Anything but visible ASCII in the annotation is not shown, and a field
    // left blank is one not said. Risk: control characters on the page, or an
    // empty firmware shown as "V..".
    [Fact]
    public void Answer_ReadsVisibleTextAlone()
    {
        byte[] control = Recorded.Lookup(Activity, 0);
        control[AnnotationAt + 3] = 0x1B;
        byte[] blank = Recorded.Lookup(Activity, 0);
        Encoding.ASCII.GetBytes(new string(' ', 63)).CopyTo(blank, AnnotationAt);

        Assert.Null(CmMessage.Answer(control, Activity, 0)!.Device);
        Assert.Equal(new ProfinetDevice(null, null, null, null), CmMessage.Answer(blank, Activity, 0)!.Device);
    }

    // The handle a request carries, to ask for the entry after it, is
    // written whole: its attributes, then its id. Risk: a lookup that asks
    // for the first entry again and never ends, or lists one PLC forever.
    [Fact]
    public void Request_CarriesTheAttributesAndTheIdOfTheHandle()
    {
        var handle = new CmHandle(7, new Guid("11223344-5566-7788-99aa-bbccddeeff00"));

        byte[] request = CmMessage.Request(Activity, 3, handle);

        Assert.Equal(7u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BodyAt + 52)));
        Assert.Equal(handle.Id, new Guid(request.AsSpan(BodyAt + 56, 16)));
    }

    // The least body an answer has holds a handle and the count of its
    // entries, and an answer of that body whose count is zero is the end of
    // the lookup, whatever handle it carries: the end gives no next entry;
    // a body one byte shorter than that is no answer and no error. Risk:
    // the end of a lookup not recognised, or a body cut inside its count
    // stopping the search.
    [Fact]
    public void Answer_OfTheLeastBodyThatCountsItsEntries_IsTheEnd_AndOneByteLessIsNone()
    {
        byte[] end = [.. Recorded.Lookup(Activity, 0, entry: false)[..BodyAt], .. new byte[24]];
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(74), 24);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(BodyAt), 5);
        end.AsSpan(BodyAt + 4, 16).Fill(0x11);

        Assert.Equal(new CmAnswer(CmHandle.None, null), CmMessage.Answer(end, Activity, 0));

        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(74), 23);

        Assert.Null(CmMessage.Answer(end, Activity, 0));
    }

    // The annotation of an entry is held to what the standard writes and to
    // what the body holds, at both ends: the shortest the standard writes
    // and the longest the body holds are read, one byte under the first and
    // one over the second are not. Risk: a device not shown for an
    // annotation of the standard's own length, or what lies beyond the
    // answer shown as the name of a device.
    [Fact]
    public void Answer_HoldsTheAnnotationToItsExactBounds()
    {
        byte[] data = Recorded.Lookup(Activity, 0);
        int most = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(74)) - 64;
        Assert.True(most >= 63, "The recorded body must hold the standard's annotation.");

        ProfinetDevice? Of(int length)
        {
            byte[] changed = [.. data];
            BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(AnnotationLengthAt), (uint)length);
            return CmMessage.Answer(changed, Activity, 0)!.Device;
        }

        Assert.NotNull(Of(63));
        Assert.NotNull(Of(most));
        Assert.Null(Of(62));
        Assert.Null(Of(most + 1));
    }
}
