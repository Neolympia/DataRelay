namespace DataRelay.Probes.Snmp;

// Reads the BER an SNMP message is written in, one element at a time, from
// bytes that came off the network: every length is checked against what is
// left before anything is read or kept, so a truncated, overlong or hostile
// answer ends in a FormatException and never in a read past its end or an
// allocation it chose.
internal ref struct BerReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _rest = data;

    public readonly bool AtEnd => _rest.IsEmpty;

    public readonly byte PeekTag() =>
        _rest.IsEmpty ? throw new FormatException("The message ends where an element should begin.") : _rest[0];

    // The next element's contents, and its tag; the reader moves past it.
    public ReadOnlySpan<byte> Read(out byte tag)
    {
        tag = PeekTag();
        if ((tag & 0x1F) == 0x1F)
        {
            // SNMP uses single-byte tags only.
            throw new FormatException("A tag of more than one byte.");
        }

        int at = 1;
        int length = Length(_rest, ref at);
        if (length > _rest.Length - at)
        {
            throw new FormatException("An element longer than the message.");
        }

        ReadOnlySpan<byte> contents = _rest.Slice(at, length);
        _rest = _rest[(at + length)..];
        return contents;
    }

    public ReadOnlySpan<byte> Read(byte tag)
    {
        ReadOnlySpan<byte> contents = Read(out byte found);
        return found == tag ? contents : throw new FormatException($"Tag 0x{found:X2} where 0x{tag:X2} was expected.");
    }

    public BerReader Enter(byte tag) => new(Read(tag));

    public int ReadInteger() => Integer(Read(BerTag.Integer));

    // A two's complement integer that fits in 32 bits, as request ids and
    // error fields are.
    public static int Integer(ReadOnlySpan<byte> contents)
    {
        if (contents.Length is 0 or > 4)
        {
            throw new FormatException("An integer of none or more than four bytes.");
        }

        int value = (sbyte)contents[0];
        foreach (byte b in contents[1..])
        {
            value = (value << 8) | b;
        }

        return value;
    }

    public static Oid DecodeOid(ReadOnlySpan<byte> contents)
    {
        if (contents.IsEmpty)
        {
            throw new FormatException("An empty object identifier.");
        }

        List<uint> arcs = [];
        ulong value = 0;
        bool first = true;
        foreach (byte b in contents)
        {
            value = (value << 7) | (uint)(b & 0x7F);
            if (value > uint.MaxValue + 80UL)
            {
                throw new FormatException("An arc too large for an object identifier.");
            }

            if ((b & 0x80) != 0)
            {
                continue;
            }

            if (first)
            {
                // The first byte carries two arcs: 40 times the first plus
                // the second, the first being 2 for anything past 79.
                uint top = value < 80 ? (uint)(value / 40) : 2;
                arcs.Add(top);
                arcs.Add((uint)(value - (top * 40)));
                first = false;
            }
            else if (value > uint.MaxValue)
            {
                throw new FormatException("An arc too large for an object identifier.");
            }
            else
            {
                arcs.Add((uint)value);
            }

            if (arcs.Count > Oid.MostArcs)
            {
                throw new FormatException("An object identifier of too many arcs.");
            }

            value = 0;
        }

        if ((contents[^1] & 0x80) != 0)
        {
            throw new FormatException("An object identifier cut inside an arc.");
        }

        return new Oid([.. arcs]);
    }

    // Short form below 128, else 0x80 plus the count of the bytes that
    // follow; the indefinite form (0x80 alone) is not allowed in SNMP.
    private static int Length(ReadOnlySpan<byte> data, ref int at)
    {
        if (at >= data.Length)
        {
            throw new FormatException("The message ends inside an element's length.");
        }

        int first = data[at++];
        if (first < 0x80)
        {
            return first;
        }

        int count = first & 0x7F;
        if (count is 0 or > 3 || count > data.Length - at)
        {
            throw new FormatException("A length of no bytes, more than three, or past the message.");
        }

        int length = 0;
        for (int i = 0; i < count; i++)
        {
            length = (length << 8) | data[at++];
        }

        return length;
    }
}
