using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa.Siemens;

// What an S7-1500's OPC UA server says about a variable, turned into what a
// transaction would call it. Siemens gives its own types (BYTE, WORD, CHAR,
// STRING, DATE, TIME...) numeric ids in its namespace, found by URI since
// the index differs from server to server; the others are the standard
// types. Seen on a 1516 V4.0 on the test bench.
internal static class S7DataTypes
{
    private static readonly Dictionary<uint, SiemensType> Siemens = new()
    {
        [3001] = SiemensTypes.Byte,
        [3002] = SiemensTypes.Word,
        [3003] = SiemensTypes.DWord,
        [3004] = SiemensTypes.LWord,
        [3006] = SiemensTypes.Time,
        [3008] = SiemensTypes.Date,
        [3009] = SiemensTypes.TimeOfDay,
        [3011] = SiemensTypes.DateAndTime,
        [3012] = SiemensTypes.Char,
        [3013] = SiemensTypes.WChar,
        [3014] = SiemensTypes.String
    };

    private static readonly Dictionary<uint, SiemensType> Standard = new()
    {
        [DataTypes.Boolean] = SiemensTypes.Bool,
        [DataTypes.SByte] = SiemensTypes.SInt,
        [DataTypes.Byte] = SiemensTypes.USInt,
        [DataTypes.Int16] = SiemensTypes.Int,
        [DataTypes.UInt16] = SiemensTypes.UInt,
        [DataTypes.Int32] = SiemensTypes.DInt,
        [DataTypes.UInt32] = SiemensTypes.UDInt,
        [DataTypes.Int64] = SiemensTypes.LInt,
        [DataTypes.UInt64] = SiemensTypes.ULInt,
        [DataTypes.Float] = SiemensTypes.Real,
        [DataTypes.Double] = SiemensTypes.LReal,
        [DataTypes.String] = SiemensTypes.WString
    };

    // DTL is a structure on the server, with read-only members, but one value
    // to a transaction.
    private const string DtlId = "DT_DTL";

    // The type of a single value of this data type, or null when DataRelay
    // has none for it.
    public static SiemensType? Of(NodeId dataType, NamespaceTable namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);

        if (dataType.NamespaceIndex == 0)
        {
            return dataType.TryGetValue(out uint standard) && Standard.TryGetValue(standard, out SiemensType? type) ? type : null;
        }

        if (namespaces.GetString(dataType.NamespaceIndex) != SiemensNodes.Namespace)
        {
            return null;
        }

        return dataType.TryGetValue(out uint number)
            ? Siemens.GetValueOrDefault(number)
            : dataType.TryGetValue(out string name) && name == DtlId ? SiemensTypes.Dtl : null;
    }

    // Kind, type and element count of a variable. A DT is served as an array
    // of its 8 bytes but is one value, and an array of DT as a matrix of n
    // rows of 8. An array of one dimension of a known type is also a tag a
    // transaction can take whole, with its elements, as long as they fit in
    // one message (OpcUaProtocol.MaxArrayLength); any other array only opens
    // into them.
    public static S7Shape Shape(NodeId dataType, int valueRank, IReadOnlyList<uint>? dimensions, bool structured, NamespaceTable namespaces)
    {
        SiemensType? type = Of(dataType, namespaces);
        bool array = valueRank >= ValueRanks.OneDimension || dimensions is { Count: > 0 };

        if (S7Values.Is(type, SiemensTypes.DateAndTime))
        {
            if (valueRank == ValueRanks.OneDimension && dimensions is [S7Values.DateAndTimeLength])
            {
                return new S7Shape(PlcNodeKind.Value, type, null);
            }

            if (valueRank == ValueRanks.TwoDimensions && dimensions is [uint rows and > 0, S7Values.DateAndTimeLength])
            {
                return Whole(type, (int)Math.Min(rows, (uint)int.MaxValue));
            }
        }

        if (array)
        {
            int? elements = Count(dimensions);
            return type is not null && valueRank == ValueRanks.OneDimension && elements is not null
                ? Whole(type, elements.Value)
                : new S7Shape(PlcNodeKind.Array, null, elements);
        }

        if (S7Values.Is(type, SiemensTypes.Dtl))
        {
            return new S7Shape(PlcNodeKind.Value, type, null);
        }

        return structured ? new S7Shape(PlcNodeKind.Structure, null, null) : new S7Shape(PlcNodeKind.Value, type, null);
    }

    private static S7Shape Whole(SiemensType type, int elements) =>
        new(PlcNodeKind.Array, elements <= OpcUaProtocol.MaxArrayLength ? type : null, elements);

    // A dimension of 0 means its length is not fixed, so there is no count.
    private static int? Count(IReadOnlyList<uint>? dimensions)
    {
        if (dimensions is not { Count: > 0 } || dimensions.Any(length => length == 0))
        {
            return null;
        }

        long count = 1;
        foreach (uint length in dimensions)
        {
            count *= length;
            if (count > int.MaxValue)
            {
                return null;
            }
        }

        return (int)count;
    }
}
