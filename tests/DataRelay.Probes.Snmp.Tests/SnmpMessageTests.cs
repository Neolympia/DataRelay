using CsCheck;
using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

// The BER of SNMP's messages, written and read, against the bytes a real
// CPU exchanged and against answers no agent should send.
public sealed class SnmpMessageTests
{
    private static byte[] Recorded(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Recordings", name));

    // A Get the probe writes is byte for byte the one a 1515F answered: SNMP
    // v1, the community, the request id, the object with a null value.
    // Risk: a request a real agent drops, so a search finds nothing.
    [Fact]
    public void Request_IsTheGetA1515FAnswered()
    {
        byte[] request = SnmpMessage.Request(BerTag.GetRequest, "public", 1, [Mib.SysDescr]);

        Assert.Equal(Recorded("cpu-1515f-get-sysdescr.req"), request);
    }

    // The answer a 1515F sent reads as its request id, no error, and the
    // object asked with its text. Risk: a real agent's answer taken for
    // malformed, or its description read wrong.
    [Fact]
    public void Response_ReadsTheAnswerOfA1515F()
    {
        SnmpResponse answer = SnmpMessage.Response(Recorded("cpu-1515f-get-sysdescr.resp"));

        SnmpBinding binding = Assert.Single(answer.Bindings);
        Assert.Equal((1, SnmpResponse.NoError, 0), (answer.RequestId, answer.ErrorStatus, answer.ErrorIndex));
        Assert.Equal((Mib.SysDescr, BerTag.OctetString), (binding.Oid, binding.Tag));
        Assert.StartsWith("Siemens, SIMATIC S7, CPU 1515F-2 PN", System.Text.Encoding.ASCII.GetString(binding.Value), StringComparison.Ordinal);
    }

    // A message that is no answer, the probe's own request among them, is
    // refused as malformed: its PDU's tag says what it is. Risk: a request
    // sent back by a host or a device that forwards it taken for an agent's
    // answer, with no value in it.
    [Fact]
    public void Response_RefusesARequest()
    {
        byte[] request = SnmpMessage.Request(BerTag.GetRequest, "public", 1, [Mib.SysDescr]);

        Assert.Throws<FormatException>(() => SnmpMessage.Response(request));
    }

    // Every answer cut short, at any byte, is refused as malformed and
    // nothing else: no read past its end, no other exception. Risk: a
    // truncated datagram from the network crashing the search, or read as
    // values that are not there.
    [Fact]
    public void Response_RefusesEveryTruncationAsMalformed()
    {
        byte[] whole = Recorded("cpu-1515f-get-sysdescr.resp");

        for (int length = 0; length < whole.Length; length++)
        {
            byte[] cut = whole[..length];
            Assert.Throws<FormatException>(() => SnmpMessage.Response(cut));
        }
    }

    // An answer with any byte changed is either read or refused as
    // malformed, never a crash of another kind. Risk: a hostile or broken
    // agent bringing a search down with one datagram.
    [Fact]
    public void Response_WithAnyByteChanged_IsReadOrRefusedAsMalformed()
    {
        byte[] whole = Recorded("cpu-1515f-get-sysdescr.resp");

        for (int at = 0; at < whole.Length; at++)
        {
            foreach (byte value in (byte[])[0x00, 0x7F, 0x80, 0x84, 0xFF])
            {
                byte[] changed = [.. whole];
                changed[at] = value;
                try
                {
                    SnmpMessage.Response(changed);
                }
                catch (FormatException)
                {
                }
            }
        }
    }

    // Whatever a datagram holds, a real answer with a few edits or bytes of
    // no answer at all, reading it gives an answer within the probe's limits
    // (at most MostBindings bindings, at most MostValueBytes of each value)
    // or a FormatException, and nothing else. Risk: a hostile agent bringing
    // a search down, or making it keep what it chose to send.
    [Fact]
    public void Response_ToAnyDatagram_IsReadWithinTheLimitsOrRefusedAsMalformed()
    {
        byte[] several = SnmpMessage.Request(BerTag.GetResponse, "public", 7, [Mib.SysDescr, Mib.SysDescr, Mib.SysDescr]);

        ByteFuzz.Edited(Recorded("cpu-1515f-get-sysdescr.resp"), several).Sample(datagram =>
        {
            SnmpResponse answer;
            try
            {
                answer = SnmpMessage.Response(datagram);
            }
            catch (FormatException)
            {
                return;
            }

            Assert.InRange(answer.Bindings.Count, 0, SnmpMessage.MostBindings);
            Assert.All(answer.Bindings, binding => Assert.InRange(binding.Value.Length, 0, SnmpMessage.MostValueBytes));
        }, iter: 20_000);
    }

    // What no SNMP agent writes is refused: a length in the indefinite form
    // or in more than three bytes, a tag of more than one byte, a length past
    // the message. Risk: a reader that trusts lengths from the network and
    // reads past them or waits for an end that never comes.
    [Theory]
    [InlineData("30 80 02 01 00 00 00")]
    [InlineData("30 84 00 00 00 03 02 01 00")]
    [InlineData("1F 01 00")]
    [InlineData("30 7F 02 01 00")]
    public void Response_RefusesWhatNoAgentWrites(string hex)
    {
        byte[] data = Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

        Assert.Throws<FormatException>(() => SnmpMessage.Response(data));
    }

    // An answer of more bindings than any request of the probe asks is
    // refused. Risk: a reader that takes in as many bindings as an agent
    // cares to send.
    [Fact]
    public void Response_RefusesMoreBindingsThanARequestAsks()
    {
        var request = new TestRequest("public", BerTag.GetRequest, 7, []);
        byte[] many = TestAgent.Response(request, 0, 0, Enumerable.Repeat((Mib.SysDescr, BerTag.Null, Array.Empty<byte>()), SnmpMessage.MostBindings + 1));

        Assert.Throws<FormatException>(() => SnmpMessage.Response(many));
    }

    // An object identifier keeps every arc, large ones and a first arc of
    // 2 with a second past 39 included, written and read back the same; one
    // of more than 128 arcs or cut inside an arc is refused. Risk: an LLDP
    // row read under another index, or an endless identifier taken in.
    [Fact]
    public void ObjectIdentifier_ReadsBackWhatIsWrittenAndRefusesTheMalformed()
    {
        Oid[] oids = [Oid.Parse("1.0.8802.1.1.2.1.3.7.1.3.1"), Oid.Parse("2.999.3"), Oid.Parse("1.3.6.1.4.1.4294967295")];

        Assert.All(oids, oid => Assert.Equal(oid, BerReader.DecodeOid(BerWriter.ObjectIdentifier(oid).AsSpan(2))));
        Assert.Throws<FormatException>(() => BerReader.DecodeOid([0x2B, .. Enumerable.Repeat((byte)0x01, Oid.MostArcs)]));
        Assert.Throws<FormatException>(() => BerReader.DecodeOid([0x2B, 0x06, 0x81]));
        Assert.Throws<FormatException>(() => BerReader.DecodeOid([0x2B, 0x90, 0x80, 0x80, 0x80, 0x80, 0x00]));
    }

    // A value longer than the 255 bytes an agent's text may have keeps its
    // first 255 alone. Risk: memory spent on whatever length an agent
    // claims, times every row of every table.
    [Fact]
    public void Response_KeepsTheFirst255BytesOfAValue()
    {
        var request = new TestRequest("public", BerTag.GetRequest, 7, []);
        byte[] answer = TestAgent.Response(request, 0, 0, [(Mib.SysDescr, BerTag.OctetString, new byte[4000])]);

        Assert.Equal(SnmpMessage.MostValueBytes, Assert.Single(SnmpMessage.Response(answer).Bindings).Value.Length);
    }

    // Each thing no agent writes is refused for its own reason, which the
    // exception names: a tag of more than one byte, a length in the
    // indefinite form (a single 0x80) and one in more than three bytes.
    // Risk: a malformed answer read some other way, as something else, and
    // reported under a reason that points the reader of a log elsewhere.
    [Theory]
    [InlineData("1F 01 00", "A tag of more than one byte.")]
    [InlineData("30 80 02 01 00 00 00", "A length of no bytes")]
    [InlineData("30 84 00 00 00 03 02 01 00", "A length of no bytes")]
    public void Response_RefusesWhatNoAgentWrites_ForTheReasonItNames(string hex, string reason)
    {
        byte[] data = Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

        FormatException refused = Assert.Throws<FormatException>(() => SnmpMessage.Response(data));

        Assert.StartsWith(reason, refused.Message, StringComparison.Ordinal);
    }

    // A length is read in the short form below 128 and in the long form as
    // the count of bytes that follow, from one to three, so an element with a
    // length of three bytes is read, and so is one whose length is in the
    // long form with nothing after it, an empty element at the end of the
    // message. Risk: a real agent's answer refused for the way it writes a
    // length, or the last element of a message lost.
    [Fact]
    public void ALength_InTheLongFormOfOneToThreeBytes_IsRead()
    {
        Assert.Equal([0xAA, 0xBB], ContentsOf([0x04, 0x83, 0x00, 0x00, 0x02, 0xAA, 0xBB]));
        Assert.Equal([0xAA], ContentsOf([0x04, 0x81, 0x01, 0xAA]));
        Assert.Empty(ContentsOf([0x04, 0x81, 0x00]));
    }

    // An answer of another version of SNMP than the one the probe speaks is
    // refused, saying so; tried with the recorded answer of a 1515F with its
    // version changed to 1. Risk: an answer of a version whose layout differs
    // taken in as a version 1 one, its fields read as something they are not.
    [Fact]
    public void Response_OfAnotherVersion_IsRefused()
    {
        byte[] answer = Recorded("cpu-1515f-get-sysdescr.resp");
        int header = answer[1] < 0x80 ? 2 : 2 + (answer[1] & 0x7F);
        Assert.Equal([0x02, 0x01, 0x00], answer[header..(header + 3)]);
        answer[header + 2] = 0x01;

        FormatException refused = Assert.Throws<FormatException>(() => SnmpMessage.Response(answer));

        Assert.Contains("another version", refused.Message, StringComparison.Ordinal);
    }

    // The arcs of an object identifier go up to the largest 32-bit number,
    // also as the second arc of a first arc of 2, which is written in the
    // first byte as 80 plus it: that is read as it is, and one past it, or
    // any arc past 32 bits after the first, is refused as too large. Risk: an
    // arc cut to 32 bits without notice, so that a row of an LLDP table is
    // read under the index of another.
    [Fact]
    public void AnArc_UpToTheLargest32BitNumber_IsRead_AndPastItRefused()
    {
        Assert.Equal(new Oid(2, uint.MaxValue), BerReader.DecodeOid(Base128(uint.MaxValue + 80UL)));
        Assert.Equal(new Oid(1, 3, uint.MaxValue), BerReader.DecodeOid([0x2B, .. Base128(uint.MaxValue)]));

        FormatException first = Assert.Throws<FormatException>(() => BerReader.DecodeOid(Base128(uint.MaxValue + 81UL)));
        FormatException second = Assert.Throws<FormatException>(() => BerReader.DecodeOid([0x2B, .. Base128(uint.MaxValue + 1UL)]));

        Assert.StartsWith("An arc too large", first.Message, StringComparison.Ordinal);
        Assert.StartsWith("An arc too large", second.Message, StringComparison.Ordinal);
    }

    // An object identifier has up to 128 arcs, as many as Oid.MostArcs, and
    // one with a single arc more is refused as one of too many arcs. Risk:
    // the longest identifier a table can have refused, or an endless one
    // taken in.
    [Fact]
    public void AnObjectIdentifier_OfTheMostArcs_IsRead_AndOneMoreRefused()
    {
        Assert.Equal(Oid.MostArcs, BerReader.DecodeOid([0x2B, .. Enumerable.Repeat((byte)0x01, Oid.MostArcs - 2)]).Arcs.Length);

        FormatException refused = Assert.Throws<FormatException>(() => BerReader.DecodeOid([0x2B, .. Enumerable.Repeat((byte)0x01, Oid.MostArcs - 1)]));

        Assert.Contains("too many arcs", refused.Message, StringComparison.Ordinal);
    }

    // An element is written with its length in the short form below 128 and
    // else as 0x80 plus the count of the bytes of the length, one up to 255
    // and two up to 65535 (high byte first); past that the request is
    // refused. Tried at each side of each limit: 127, 128, 255, 256, 65535
    // and 65536. Risk: a request a real agent drops for a length written in
    // the wrong form, or one cut at 64 KB without a word.
    [Theory]
    [InlineData(127, "04 7F")]
    [InlineData(128, "04 81 80")]
    [InlineData(255, "04 81 FF")]
    [InlineData(256, "04 82 01 00")]
    [InlineData(65535, "04 82 FF FF")]
    public void AnElementsLength_IsWrittenInTheFewestBytesItsSizeAllows(int size, string start)
    {
        byte[] element = BerWriter.Element(BerTag.OctetString, new byte[size]);

        byte[] head = Convert.FromHexString(start.Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal(head, element[..head.Length]);
        Assert.Equal(head.Length + size, element.Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => BerWriter.Element(BerTag.OctetString, new byte[65536]));
    }

    // An integer is written in the fewest bytes of its two's complement, a
    // byte that is only the sign left out and kept where leaving it out would
    // change the sign: 127 is one byte and 128 two (a zero first), -128 is one
    // byte and -129 two. Tried with the integers at each side of those limits
    // and the ends of 32 bits. Risk: a request id or an error field a real
    // agent reads as another number.
    [Theory]
    [InlineData(0, "02 01 00")]
    [InlineData(127, "02 01 7F")]
    [InlineData(128, "02 02 00 80")]
    [InlineData(255, "02 02 00 FF")]
    [InlineData(256, "02 02 01 00")]
    [InlineData(32768, "02 03 00 80 00")]
    [InlineData(-1, "02 01 FF")]
    [InlineData(-128, "02 01 80")]
    [InlineData(-129, "02 02 FF 7F")]
    [InlineData(int.MaxValue, "02 04 7F FF FF FF")]
    [InlineData(int.MinValue, "02 04 80 00 00 00")]
    public void AnInteger_IsWrittenInTheFewestBytesOfItsTwosComplement(int value, string hex)
    {
        byte[] written = BerWriter.Integer(value);

        Assert.Equal(Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)), written);
        Assert.Equal(value, BerReader.Integer(written.AsSpan(2)));
    }

    // A binding's value is a whole number only when it is an integer of one
    // to four bytes, read in two's complement (the first byte gives the
    // sign); empty, of five bytes or of another type it is none. Risk: a
    // number made of an agent's text, or of bytes past the four the reader
    // is built for.
    [Theory]
    [InlineData(BerTag.Integer, "", null)]
    [InlineData(BerTag.Integer, "01", 1)]
    [InlineData(BerTag.Integer, "FF", -1)]
    [InlineData(BerTag.Integer, "00FF", 255)]
    [InlineData(BerTag.Integer, "FF7F", -129)]
    [InlineData(BerTag.Integer, "80000000", int.MinValue)]
    [InlineData(BerTag.Integer, "0100000000", null)]
    [InlineData(BerTag.OctetString, "01", null)]
    public void ABindingsNumber_IsAnIntegerOfOneToFourBytes(byte tag, string hex, int? number)
    {
        var binding = new SnmpBinding(Mib.SysDescr, tag, Convert.FromHexString(hex));

        Assert.Equal(number, binding.Number);
    }

    // The contents of the first element of the bytes, read by a reader that
    // lives only here: a reader is a ref struct, which no lambda may hold.
    private static byte[] ContentsOf(byte[] element)
    {
        var reader = new BerReader(element);
        return reader.Read(out _).ToArray();
    }

    // A number as the groups of seven bits an arc is written in, the last
    // without the continuation bit.
    private static byte[] Base128(ulong value)
    {
        List<byte> groups = [];
        do
        {
            groups.Insert(0, (byte)(value & 0x7F));
            value >>= 7;
        }
        while (value > 0);

        for (int i = 0; i < groups.Count - 1; i++)
        {
            groups[i] |= 0x80;
        }

        return [.. groups];
    }
}
