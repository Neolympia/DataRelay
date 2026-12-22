using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// How the browse turns what an S7-1500's server says about a variable into
// what a transaction would call it.
public sealed class S7DataTypesTests
{
    // A server whose namespaces put Siemens's at index 5, not the 3 of the
    // bench, with another vendor's namespace at 3.
    private static NamespaceTable Namespaces()
    {
        var table = new NamespaceTable();
        table.Append("urn:SIMATIC.S7-1500.OPC-UA.Application:PLC_1");
        table.Append("http://opcfoundation.org/UA/DI/");
        table.Append("http://vendor.example/other");
        table.Append("urn:spare");
        table.Append(SiemensNodes.Namespace);
        return table;
    }

    public static TheoryData<uint, PlcType> StandardTypes => new()
    {
        { DataTypes.Boolean, SiemensTypes.Bool },
        { DataTypes.SByte, SiemensTypes.SInt },
        { DataTypes.Byte, SiemensTypes.USInt },
        { DataTypes.Int16, SiemensTypes.Int },
        { DataTypes.UInt16, SiemensTypes.UInt },
        { DataTypes.Int32, SiemensTypes.DInt },
        { DataTypes.UInt32, SiemensTypes.UDInt },
        { DataTypes.Int64, SiemensTypes.LInt },
        { DataTypes.UInt64, SiemensTypes.ULInt },
        { DataTypes.Float, SiemensTypes.Real },
        { DataTypes.Double, SiemensTypes.LReal },
        { DataTypes.String, SiemensTypes.WString }
    };

    // Every standard OPC UA type an S7-1500 serves maps to the PLC type it
    // stands for (USInt is the standard Byte, WString the standard String),
    // so a tag picked from the tree reads and writes as the one typed by
    // hand would.
    [Theory]
    [MemberData(nameof(StandardTypes))]
    public void Of_MapsEachStandardTypeToItsPlcType(uint id, PlcType expected)
    {
        Assert.Same(expected, S7DataTypes.Of(new NodeId(id), Namespaces()));
    }

    public static TheoryData<uint, PlcType> OwnTypes => new()
    {
        { 3001, SiemensTypes.Byte },
        { 3002, SiemensTypes.Word },
        { 3003, SiemensTypes.DWord },
        { 3004, SiemensTypes.LWord },
        { 3006, SiemensTypes.Time },
        { 3008, SiemensTypes.Date },
        { 3009, SiemensTypes.TimeOfDay },
        { 3011, SiemensTypes.DateAndTime },
        { 3012, SiemensTypes.Char },
        { 3013, SiemensTypes.WChar },
        { 3014, SiemensTypes.String }
    };

    // Every Siemens type is found by its id in the Siemens namespace wherever
    // that namespace sits in the server's table, and the same id in any other
    // namespace is no type of ours: matching by index would give another
    // vendor's type, or miss Siemens's on a server that orders them otherwise.
    [Theory]
    [MemberData(nameof(OwnTypes))]
    public void Of_FindsSiemensTypesByNamespaceUriNotIndex(uint id, PlcType expected)
    {
        NamespaceTable namespaces = Namespaces();

        Assert.Same(expected, S7DataTypes.Of(new NodeId(id, 5), namespaces));
        Assert.Null(S7DataTypes.Of(new NodeId(id, 3), namespaces));
    }

    // A type DataRelay has no name for (an S5TIME, an LTIME, a vendor's own)
    // has no type, so the browse shows it but never offers it as a tag.
    [Fact]
    public void Of_GivesNoTypeForOneItDoesNotKnow()
    {
        NamespaceTable namespaces = Namespaces();

        Assert.Null(S7DataTypes.Of(new NodeId(3005u, 5), namespaces));
        Assert.Null(S7DataTypes.Of(new NodeId(DataTypes.Guid), namespaces));
        Assert.Null(S7DataTypes.Of(new NodeId("DT_\"Recipe\"", 5), namespaces));
    }

    // A DT, which the server serves as an array of its eight bytes, and a
    // DTL, which it serves as a structure, are each one value of their type:
    // shown as arrays or structures, they could not be picked as the
    // temporal tags they are.
    [Fact]
    public void Shape_TakesDtAndDtlAsSingleValues()
    {
        NamespaceTable namespaces = Namespaces();

        Assert.Equal(
            new S7Shape(PlcNodeKind.Value, SiemensTypes.DateAndTime, null),
            S7DataTypes.Shape(new NodeId(3011u, 5), ValueRanks.OneDimension, [8], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Value, SiemensTypes.Dtl, null),
            S7DataTypes.Shape(new NodeId("DT_DTL", 5), ValueRanks.Scalar, null, structured: true, namespaces));
    }

    // An array opens into its elements and counts them; one of a single
    // dimension and a known type, of at most OpcUaProtocol.MaxArrayLength, can
    // also be taken whole, as a tag of its type and elements, and an array of
    // DT, which the server serves as n rows of 8 bytes, as n DT. An array of
    // more dimensions, of an unknown type or longer than a tag holds has no
    // type of its own, and one whose length is not fixed has no count, rather
    // than a wrong one, whether the server gives no dimensions at all or one
    // of them is 0. Tried with Byte, Int, DTL, DT and the limit.
    // Risk: an array dragged whole that no transaction can take, or one that
    // can only be taken an element at a time.
    [Fact]
    public void Shape_CountsArraysAndTakesThoseThatFitWhole()
    {
        NamespaceTable namespaces = Namespaces();

        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, SiemensTypes.Byte, 16),
            S7DataTypes.Shape(new NodeId(3001u, 5), ValueRanks.OneDimension, [16], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, SiemensTypes.Int, 3),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, [3], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, SiemensTypes.Dtl, 2),
            S7DataTypes.Shape(new NodeId("DT_DTL", 5), ValueRanks.OneDimension, [2], structured: true, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, SiemensTypes.DateAndTime, 4),
            S7DataTypes.Shape(new NodeId(3011u, 5), ValueRanks.TwoDimensions, [4, 8], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, SiemensTypes.Int, OpcUaProtocol.MaxArrayLength),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, [OpcUaProtocol.MaxArrayLength], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, OpcUaProtocol.MaxArrayLength + 1),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, [OpcUaProtocol.MaxArrayLength + 1], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, 6),
            S7DataTypes.Shape(new NodeId(3001u, 5), 2, [2, 3], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, 2),
            S7DataTypes.Shape(new NodeId(DataTypes.Guid), ValueRanks.OneDimension, [2], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, null),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, [0], structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, null),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, null, structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Array, null, null),
            S7DataTypes.Shape(new NodeId(DataTypes.Int16), ValueRanks.OneDimension, [3, 0], structured: false, namespaces));
    }

    // A variable whose data type is a structure opens into its members; any
    // other is one value, with or without a type.
    [Fact]
    public void Shape_OpensStructuresAndKeepsTheRestAsValues()
    {
        NamespaceTable namespaces = Namespaces();

        Assert.Equal(
            new S7Shape(PlcNodeKind.Structure, null, null),
            S7DataTypes.Shape(new NodeId("DT_\"Recipe\"", 5), ValueRanks.Scalar, null, structured: true, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Value, SiemensTypes.String, null),
            S7DataTypes.Shape(new NodeId(3014u, 5), ValueRanks.Scalar, null, structured: false, namespaces));
        Assert.Equal(
            new S7Shape(PlcNodeKind.Value, null, null),
            S7DataTypes.Shape(new NodeId(3005u, 5), ValueRanks.Scalar, null, structured: false, namespaces));
    }
}
