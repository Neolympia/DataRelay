using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using CsCheck;
using Xunit;

namespace DataRelay.Probes.Profinet.Tests;

// The frames of a DCP Identify, against those recorded on a 1515F's cable.
public sealed class DcpFrameTests
{
    private const int LengthAt = 24;
    private const int BlocksAt = 26;

    // The request is, byte for byte, the Identify All a real CPU answered.
    // Risk: a frame no device answers, or one that asks for something else
    // than who is there.
    [Fact]
    public void IdentifyAll_IsTheRequestARealCpuAnswered()
    {
        string expected = "010ECF000000" + "020000000001" + "8892" + "FEFE" + "0500" + "44524C59" + "0080" + "0004" + "FFFF0000";

        Assert.Equal(expected.PadRight(120, '0'), Convert.ToHexString(DcpFrame.IdentifyAll(Recorded.Own, Recorded.Id)));
    }

    // A real CPU's answer gives its ids, its type and name of station, its
    // address and the MAC it came from, with or without a priority tag.
    // Risk: a PLC on the cable never shown, or with another's data.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Answer_ReadsARealCpu(bool tagged)
    {
        byte[] frame = Recorded.Answer();
        byte[] read = tagged ? [.. frame[..12], 0x81, 0x00, 0xC0, 0x00, .. frame[12..]] : frame;

        DcpAnswer expected = new(
            new ProfinetDevice(0x002A, 0x010E, "S7-1500", "plcxb1.profinetxainterfacexb1036c"),
            PhysicalAddress.Parse("AC6417000083"),
            IPAddress.Parse("10.0.5.12"));
        Assert.Equal(expected, DcpFrame.Answer(read, Recorded.Own, Recorded.Id));
    }

    // Only a successful Identify answer to this request, sent to this
    // computer, is one: a frame whose destination, type, frame id, service,
    // kind or request id differs is not. Risk: cyclic traffic, or the answer
    // to another program's search, read as a device.
    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(21)]
    public void Answer_IsOnlyToThisRequest(int changed)
    {
        byte[] frame = Recorded.Answer();
        frame[changed] ^= 0x10;

        Assert.Null(DcpFrame.Answer(frame, Recorded.Own, Recorded.Id));
    }

    // A frame cut anywhere before its declared end is no answer. Risk: a
    // read past the frame, or a device shown with half of its data.
    [Fact]
    public void Answer_CutAnywhere_IsNone()
    {
        byte[] frame = Recorded.Answer();

        Assert.All(Enumerable.Range(0, frame.Length), length => Assert.Null(DcpFrame.Answer(frame.AsSpan(0, length), Recorded.Own, Recorded.Id)));
    }

    // Whatever any one byte of an answer becomes, reading it ends, without
    // an exception. Risk: one malformed device stopping the search.
    [Fact]
    public void Answer_WithAnyByteChanged_NeverThrows()
    {
        byte[] frame = Recorded.Answer();
        for (int at = 0; at < frame.Length; at++)
        {
            byte kept = frame[at];
            for (int value = 0; value <= byte.MaxValue; value++)
            {
                frame[at] = (byte)value;
                Assert.Null(Record.Exception(() => DcpFrame.Answer(frame, Recorded.Own, Recorded.Id)));
            }

            frame[at] = kept;
        }
    }

    // Whatever a frame holds, a real answer with a few edits or bytes of no
    // answer at all, reading it gives no answer or one whose texts are
    // visible ASCII of at most 240 characters, and never an exception. Risk:
    // one hostile device stopping the search, or putting control characters
    // or a text of its choosing on the page and the terminal.
    [Fact]
    public void Answer_ToAnyFrame_IsNoneOrVisibleText()
    {
        ByteFuzz.Edited(Recorded.Answer()).Sample(frame =>
        {
            DcpAnswer? answer = DcpFrame.Answer(frame, Recorded.Own, Recorded.Id);

            Assert.All([answer?.Device.StationType, answer?.Device.StationName], DeviceTexts.AssertShown);
        }, iter: 20_000);
    }

    // A block that declares more than the frame holds makes it no answer.
    // Risk: bytes of one block read as another's.
    [Fact]
    public void Answer_WithABlockPastItsEnd_IsNone()
    {
        Assert.Null(Read([2, 2, 0, 9, 0, 0, .. "plc"u8]));
    }

    // A device with no address says 0.0.0.0 and no name by an empty one:
    // both are null; so is a text that is not visible ASCII. Risk: a PLC
    // still to be addressed shown at 0.0.0.0, or control characters of a
    // hostile device on the page and the terminal.
    [Fact]
    public void Answer_LeavesOutWhatIsNotSet()
    {
        DcpAnswer? answer = Read([1, 2, 0, 14, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 0, 2, 0, 0, 2, 1, 0, 4, 0, 0, 0x1B, 0x5B]);

        Assert.NotNull(answer);
        Assert.Null(answer.Address);
        Assert.Equal(new ProfinetDevice(null, null, null, null), answer.Device);
    }

    // A block of odd length is followed by a filler, which the last one may
    // lack; blocks too short to hold their field are passed over. Risk: the
    // blocks after an odd name read one byte off.
    [Fact]
    public void Answer_KeepsToEvenBytes()
    {
        DcpAnswer? answer = Read([2, 3, 0, 3, 0, 0, 0x2A, 0, 1, 2, 0, 0, 2, 1, 0, 5, 0, 0, .. "abc"u8, 0, 2, 2, 0, 5, 0, 0, .. "plc"u8]);

        Assert.Equal(new ProfinetDevice(null, null, "abc", "plc"), answer?.Device);
    }

    private static DcpAnswer? Read(byte[] blocks)
    {
        byte[] frame = [.. Recorded.Answer().AsSpan(0, BlocksAt), .. blocks];
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(LengthAt), (ushort)blocks.Length);
        return DcpFrame.Answer(frame, Recorded.Own, Recorded.Id);
    }

    // A frame with a priority tag that is cut anywhere is no answer and no
    // error, in particular one cut inside the tag itself. Risk: a datagram
    // truncated on the cable stopping the search of a computer's network.
    [Fact]
    public void Answer_TaggedAndCutAnywhere_IsNone()
    {
        byte[] frame = Recorded.Answer();
        byte[] tagged = [.. frame[..12], 0x81, 0x00, 0xC0, 0x00, .. frame[12..]];

        Assert.All(Enumerable.Range(0, tagged.Length), length => Assert.Null(DcpFrame.Answer(tagged.AsSpan(0, length), Recorded.Own, Recorded.Id)));
        Assert.NotNull(DcpFrame.Answer(tagged, Recorded.Own, Recorded.Id));
    }

    // An answer with no block at all, which says nothing about its device, is
    // still an answer: the device is there and has said nothing yet. Risk:
    // a device that answers with no blocks dropped from the search.
    [Fact]
    public void Answer_WithNoBlocks_IsADeviceThatSaidNothing()
    {
        DcpAnswer? answer = Read([]);

        Assert.NotNull(answer);
        Assert.Equal(new ProfinetDevice(null, null, null, null), answer.Device);
        Assert.Null(answer.Address);
    }

    // A block header that is the last thing in the frame and declares data
    // that is not there makes the frame no answer, however little it
    // declares. Risk: a block cut off at its header read as the end of the
    // blocks, and the device shown with what came before it.
    [Fact]
    public void Answer_WithABlockHeaderAtTheEndThatDeclaresMore_IsNone()
    {
        Assert.Null(Read([2, 2, 0, 1]));
    }

    // An address block of one IPv4 address alone, without a mask or a
    // gateway, gives the address, and a name or a type of exactly the most
    // characters the standard allows is read where one character more is
    // not. Risk: an address left out for the mask it lacks, or a name of
    // the longest length not shown.
    [Fact]
    public void Answer_ReadsTheShortestAddressBlock_AndTheLongestText()
    {
        byte[] longest = [.. Enumerable.Repeat((byte)'a', 240)];
        byte[] tooLong = [.. longest, (byte)'a'];

        DcpAnswer? address = Read([1, 2, 0, 6, 0, 0, 10, 0, 5, 12]);
        DcpAnswer? most = Read([2, 2, 0, 242, 0, 0, .. longest]);
        DcpAnswer? past = Read([2, 2, 0, 243, 0, 0, .. tooLong]);

        Assert.Equal(IPAddress.Parse("10.0.5.12"), address?.Address);
        Assert.Equal(new string('a', 240), most?.Device.StationName);
        Assert.Null(past?.Device.StationName);
    }
}
