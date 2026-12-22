namespace DataRelay.Probes.Snmp;

// Writes the BER of the requests the probe sends: a few small elements,
// each written whole with its definite length.
internal static class BerWriter
{
    public static byte[] Element(byte tag, ReadOnlySpan<byte> contents)
    {
        byte[] length = contents.Length switch
        {
            < 0x80 => [(byte)contents.Length],
            < 0x100 => [0x81, (byte)contents.Length],
            < 0x10000 => [0x82, (byte)(contents.Length >> 8), (byte)contents.Length],
            _ => throw new ArgumentOutOfRangeException(nameof(contents), "An element of SNMP's requests stays below 64 KB."),
        };
        return [tag, .. length, .. contents];
    }

    // The fewest bytes of the two's complement, as DER asks.
    public static byte[] Integer(int value)
    {
        byte[] bytes = [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
        int skip = 0;
        while (skip < 3 && ((bytes[skip] == 0x00 && bytes[skip + 1] < 0x80) || (bytes[skip] == 0xFF && bytes[skip + 1] >= 0x80)))
        {
            skip++;
        }

        return Element(BerTag.Integer, bytes.AsSpan(skip));
    }

    public static byte[] ObjectIdentifier(Oid oid)
    {
        ReadOnlySpan<uint> arcs = oid.Arcs;
        List<byte> contents = [];
        Arc(contents, (40UL * arcs[0]) + arcs[1]);
        foreach (uint arc in arcs[2..])
        {
            Arc(contents, arc);
        }

        return Element(BerTag.ObjectIdentifier, [.. contents]);
    }

    // Base 128, most significant group first, every group but the last with
    // its top bit set.
    private static void Arc(List<byte> contents, ulong arc)
    {
        int groups = 1;
        for (ulong rest = arc >> 7; rest > 0; rest >>= 7)
        {
            groups++;
        }

        for (int group = groups - 1; group >= 0; group--)
        {
            byte bits = (byte)((arc >> (7 * group)) & 0x7F);
            contents.Add(group > 0 ? (byte)(bits | 0x80) : bits);
        }
    }
}
