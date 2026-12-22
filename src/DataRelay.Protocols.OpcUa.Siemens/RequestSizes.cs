using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa.Siemens;

// The requests a list of tags is split into so that none carries values of
// more than MostBytes. An S7-1500's server refuses a whole read whose answer
// passes about 2 MiB (BadResponseTooLarge) whatever the client accepts; a
// write carries its values in the request, whose limit is not known, so
// writes are split the same way. Half the limit seen leaves room for the
// message's headers and the node ids, which the SDK keeps to the nodes per
// request the server declares. The size is the most a value can take: a
// text at its MaxLength, three bytes of UTF-8 a character; a text the PLC
// holds longer than its tag declares fails the run either way, since it does
// not fit the tag.
// An array larger than one request is read and written in slices, each a
// range of its own.
internal static class RequestSizes
{
    public const int MostBytes = 1 << 20;

    // What a value takes beside its elements: the masks of its DataValue and
    // Variant, a status code, an array's length and a matrix's dimensions.
    private const int PerNode = 32;

    // The most bytes a character takes in UTF-8, as OPC UA carries a text:
    // three for one UTF-16 unit, four for a pair.
    private const int PerCharacter = 3;

    public static long Bytes(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return PerNode + ((long)(tag.Elements ?? 1) * ElementBytes(tag));
    }

    public static List<TagPiece[]> Split(IReadOnlyList<PlcTag> tags, int mostBytes)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var requests = new List<TagPiece[]>();
        var current = new List<TagPiece>();
        long room = mostBytes;

        void Close()
        {
            requests.Add([.. current]);
            current.Clear();
            room = mostBytes;
        }

        for (int i = 0; i < tags.Count; i++)
        {
            PlcTag tag = tags[i];
            long bytes = Bytes(tag);
            int each = ElementBytes(tag);

            // A tag that fits in a request of its own is kept whole, as is a
            // single value, which is never near the limit: alone in its
            // request, the server is left to judge it.
            if (bytes <= mostBytes || tag.Elements is not { } elements || PerNode + each > mostBytes)
            {
                if (bytes > room && current.Count > 0)
                {
                    Close();
                }

                current.Add(new TagPiece(i, tag, 0, Slice: false));
                room -= bytes;
                continue;
            }

            // A longer array fills what is left of the request, then whole
            // requests, its last slice leaving room for the tags after it.
            int offset = 0;
            while (offset < elements)
            {
                int count = (int)Math.Min(elements - offset, Math.Max(0, (room - PerNode) / each));
                if (count < 1)
                {
                    Close();
                    continue;
                }

                current.Add(new TagPiece(i, tag with { Start = tag.Start + offset, Elements = count }, offset, Slice: true));
                room -= PerNode + ((long)count * each);
                offset += count;
            }
        }

        if (current.Count > 0)
        {
            Close();
        }

        return requests;
    }

    // As the server encodes one element (a Variant's value or one of its
    // array): a DATE as days in a UInt16, a DATE_AND_TIME as eight bytes
    // with a length when it stands alone, a DTL as an ExtensionObject with
    // the id of its type, a length and twelve bytes.
    private static int ElementBytes(PlcTag tag) => S7Values.Is(tag.Type, SiemensTypes.String) || S7Values.Is(tag.Type, SiemensTypes.WString)
        ? 4 + (PerCharacter * (tag.MaxLength ?? 0))
        : FixedBytes.TryGetValue(tag.Type, out int bytes)
            ? bytes
            : throw new ArgumentOutOfRangeException(nameof(tag), tag.Type, "No size is known for this type.");

    private static readonly Dictionary<PlcType, int> FixedBytes = new(ReferenceEqualityComparer.Instance)
    {
        [SiemensTypes.Bool] = 1,
        [SiemensTypes.Byte] = 1,
        [SiemensTypes.SInt] = 1,
        [SiemensTypes.USInt] = 1,
        [SiemensTypes.Char] = 1,
        [SiemensTypes.Int] = 2,
        [SiemensTypes.UInt] = 2,
        [SiemensTypes.Word] = 2,
        [SiemensTypes.WChar] = 2,
        [SiemensTypes.Date] = 2,
        [SiemensTypes.DInt] = 4,
        [SiemensTypes.UDInt] = 4,
        [SiemensTypes.DWord] = 4,
        [SiemensTypes.Real] = 4,
        [SiemensTypes.Time] = 4,
        [SiemensTypes.TimeOfDay] = 4,
        [SiemensTypes.LInt] = 8,
        [SiemensTypes.ULInt] = 8,
        [SiemensTypes.LWord] = 8,
        [SiemensTypes.LReal] = 8,
        [SiemensTypes.DateAndTime] = 12,
        [SiemensTypes.Dtl] = 64,
    };
}
