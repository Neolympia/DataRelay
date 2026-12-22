using System.Globalization;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// The size of a tag's value in an OPC UA message, and the requests a list of
// tags is split into by it.
public sealed class RequestSizesTests
{
    private const string Address = "\"Linea\".\"Pesi\"";

    private static PlcTag Tag(PlcType type, int? elements = null, int? maxLength = null, int start = 0) => new(Address, type, maxLength, elements, start);

    public static TheoryData<PlcType> Types => [.. SiemensTypes.Instance.All];

    // The size of a value is never below the bytes the OPC UA library
    // encodes it in, as the server encodes it back: every type DataRelay
    // knows, alone and as arrays of 1 and 10 elements, the texts at their
    // longest with '€', three bytes of UTF-8 each. Risk: a request estimated
    // under the limit that the server still refuses whole.
    [Theory]
    [MemberData(nameof(Types))]
    public void Bytes_AreNeverBelowWhatTheValueEncodesIn(PlcType type)
    {
        int? maxLength = type.Name switch
        {
            nameof(SiemensTypes.String) => 254,
            nameof(SiemensTypes.WString) => 16382,
            _ => null
        };

        foreach (int? elements in new int?[] { null, 1, 10 })
        {
            PlcTag tag = Tag(type, elements, maxLength);
            object one = Worst(type, maxLength);
            object value = elements is { } count ? Filled(one, count) : one;

            Variant server = S7Arrays.ToServer(value, tag, "x");

            Assert.True(Encoded(server) <= RequestSizes.Bytes(tag), $"{type} × {elements?.ToString(CultureInfo.InvariantCulture) ?? "1, alone"}: {Encoded(server)} bytes encoded, {RequestSizes.Bytes(tag)} expected at most.");
        }
    }

    // Tags whose values fit together go in one request, whole and in their
    // order. Tried with 1000 INTs. Risk: the common read costing more than
    // one request.
    [Fact]
    public void TagsThatFitTogether_AreOneRequest()
    {
        PlcTag[] tags = [.. Enumerable.Range(0, 1000).Select(_ => Tag(SiemensTypes.Int))];

        TagPiece[] request = Assert.Single(RequestSizes.Split(tags, RequestSizes.MostBytes));

        Assert.Equal(Enumerable.Range(0, 1000), request.Select(piece => piece.Index));
        Assert.All(request, piece => Assert.False(piece.Slice));
        Assert.All(request, piece => Assert.Same(tags[piece.Index], piece.Tag));
    }

    // No request carries more than the limit, every tag is in exactly one
    // request when it fits in one, and the order of the list is kept. Tried
    // with 200 WSTRING[16382] (about 9.8 MB), with limits of 1 MiB and of
    // the bytes of exactly two of them. Risk: a request the server refuses,
    // or a value given back to another tag.
    [Theory]
    [InlineData(RequestSizes.MostBytes)]
    [InlineData(2 * (32 + 4 + (3 * 16382)))]
    public void LongTexts_AreSplitUnderTheLimit_InTheirOrder(int mostBytes)
    {
        PlcTag[] tags = [.. Enumerable.Range(0, 200).Select(_ => Tag(SiemensTypes.WString, maxLength: 16382))];

        List<TagPiece[]> requests = SplitUnder(tags, mostBytes);

        Assert.Equal(Enumerable.Range(0, 200), requests.SelectMany(request => request).Select(piece => piece.Index));
        Assert.All(requests.SelectMany(request => request), piece => Assert.False(piece.Slice));
    }

    // An array larger than the limit is cut into slices that each fit, cover
    // its elements once and in order from its Start, and fill their requests
    // before the next begins; the tags around it stay whole. Tried with an
    // array of 10 000 WSTRING[100] from Start 7 between two INTs, and with
    // 200 000 LREAL, under 1 MiB, and with 7 DATE_AND_TIME under the bytes of
    // three. Risk: an element read twice or never, slices sent out of place,
    // or a slice the server still refuses.
    [Theory]
    [InlineData("WString", 10_000, 100, RequestSizes.MostBytes)]
    [InlineData("LReal", 200_000, null, RequestSizes.MostBytes)]
    [InlineData("DateAndTime", 7, null, 32 + (3 * 12))]
    public void AnArrayLargerThanTheLimit_IsSplitInSlices(string typeName, int elements, int? maxLength, int mostBytes)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        PlcTag array = Tag(type, elements, maxLength, start: 7);
        PlcTag[] tags = [Tag(SiemensTypes.Int), array, Tag(SiemensTypes.Int)];

        List<TagPiece[]> requests = SplitUnder(tags, mostBytes);

        TagPiece[] pieces = [.. requests.SelectMany(request => request)];
        Assert.Equal(tags[0], pieces[0].Tag);
        Assert.Equal(tags[2], pieces[^1].Tag);
        TagPiece[] slices = pieces[1..^1];
        Assert.True(slices.Length > 1);
        Assert.All(slices, slice => Assert.True(slice.Slice && slice.Index == 1));
        Assert.Equal(elements, slices.Sum(slice => slice.Tag.Elements));
        int next = 0;
        foreach (TagPiece slice in slices)
        {
            Assert.Equal(next, slice.Offset);
            Assert.Equal(array.Start + slice.Offset, slice.Tag.Start);
            Assert.Equal(array with { Start = slice.Tag.Start, Elements = slice.Tag.Elements }, slice.Tag);
            next += slice.Tag.Elements!.Value;
        }

        Assert.All(requests.SkipLast(1), request => Assert.True(mostBytes - request.Sum(piece => RequestSizes.Bytes(piece.Tag)) < RequestSizes.Bytes(Tag(type, 1, maxLength))));
    }

    // The requests of a split, each checked to be neither empty nor over
    // the limit.
    private static List<TagPiece[]> SplitUnder(PlcTag[] tags, int mostBytes)
    {
        List<TagPiece[]> requests = RequestSizes.Split(tags, mostBytes);
        Assert.All(requests, request => Assert.InRange(request.Sum(piece => RequestSizes.Bytes(piece.Tag)), 1, mostBytes));
        return requests;
    }

    // The worst value of a type for its size: the widest characters, the
    // longest text.
    private static object Worst(PlcType type, int? maxLength) => type.Name switch
    {
        nameof(SiemensTypes.Bool) => true,
        nameof(SiemensTypes.SInt) => sbyte.MinValue,
        nameof(SiemensTypes.Byte) or nameof(SiemensTypes.USInt) => byte.MaxValue,
        nameof(SiemensTypes.Int) => short.MinValue,
        nameof(SiemensTypes.Word) or nameof(SiemensTypes.UInt) => ushort.MaxValue,
        nameof(SiemensTypes.DInt) or nameof(SiemensTypes.Time) => int.MinValue,
        nameof(SiemensTypes.DWord) or nameof(SiemensTypes.UDInt) => uint.MaxValue,
        nameof(SiemensTypes.TimeOfDay) => 86_399_999u,
        nameof(SiemensTypes.LInt) => long.MinValue,
        nameof(SiemensTypes.LWord) or nameof(SiemensTypes.ULInt) => ulong.MaxValue,
        nameof(SiemensTypes.Real) => float.MaxValue,
        nameof(SiemensTypes.LReal) => double.MaxValue,
        nameof(SiemensTypes.Char) => 'é',
        nameof(SiemensTypes.WChar) => '€',
        nameof(SiemensTypes.String) or nameof(SiemensTypes.WString) => new string('€', maxLength!.Value),
        nameof(SiemensTypes.Date) => new DateTime(2026, 11, 12),
        _ => new DateTime(2026, 11, 12, 10, 30, 15, 250)
    };

    private static Array Filled(object one, int count)
    {
        var array = Array.CreateInstance(one.GetType(), count);
        for (int i = 0; i < count; i++)
        {
            array.SetValue(one, i);
        }

        return array;
    }

    private static int Encoded(Variant server)
    {
        var context = ServiceMessageContext.CreateEmpty(new EngineTelemetry(NullLoggerFactory.Instance));
        context.NamespaceUris.Append(SiemensNodes.Namespace);
        using var encoder = new BinaryEncoder(context);
        encoder.WriteDataValue(null, new DataValue(server));
        return encoder.CloseAndReturnBuffer()!.Length;
    }
}
