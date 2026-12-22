using CsCheck;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// What an S7-1500's server answers for a tag is whatever its memory holds,
// and whatever a server of another make or version sends in its place.
public sealed class S7ValuesFuzzTest
{
    private static readonly ExpandedNodeId DtlEncoding = new("TE_DTL", 0, SiemensNodes.Namespace, 0);

    // The forms the server keeps its dates in, edited from ones the bench's
    // server sent.
    private static readonly Gen<byte[]> DateAndTime = ByteFuzz.Edited(Convert.FromHexString("2610301234567896"));

    private static readonly Gen<object?> Own = Gen.OneOf(
        ByteFuzz.Edited(Convert.FromHexString("EA070A1E060C2238BCCC5B07")).Select(body => (object?)new ExtensionObject(DtlEncoding, ByteString.From(body))),
        Gen.Const((object?)new ExtensionObject(DtlEncoding, "not bytes")),
        DateAndTime.Select(bytes => (object?)bytes),
        DateAndTime.Array[0, 3].Select(rows => (object?)rows.Select(row => ByteString.From(row)).ToArray()),
        DateAndTime.Select(bytes => (object?)Variant.From(bytes.ToArrayOf().ToMatrix(1, bytes.Length))));

    // Whatever value the server gives for a tag of any Siemens type, alone or
    // an array, a slice of a longer one included, reading it gives the value
    // the transaction holds or ValueNotConvertible naming the tag. Any other
    // exception would stop the run without the reason the PLC is told for
    // every other value that is none of its tag's type.
    [Fact]
    public void AnyValueFromTheServer_IsReadOrRefusedWithAReason()
    {
        IReadOnlyList<PlcType> types = SiemensTypes.Instance.All;

        Gen.Select(ValueFuzz.Any(Own), Gen.Int[0, types.Count - 1], Gen.Int[0, 2]).Sample((value, type, form) =>
        {
            // What OPC UA has no type for, no server can send.
            if (!VariantHelper.TryCastFrom(value, out Variant read))
            {
                return;
            }

            var tag = new PlcTag("\"Db\".\"X\"", types[type], null, form == 0 ? null : form, form == 2 ? 4 : 0);

            Exception? error = Record.Exception(() => S7Arrays.FromServer(read, tag, "x", tag.Start));

            Assert.True(error is null or TransactionException { Error.Code: ErrorCode.ValueNotConvertible }, error?.ToString());
        }, iter: 20_000);
    }
}
