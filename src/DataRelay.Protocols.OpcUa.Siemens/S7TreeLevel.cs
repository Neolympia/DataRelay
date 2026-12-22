using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa.Siemens;

// One level of an S7-1500's tree: the global data blocks, or the members of
// a data block, structure or array. The server answers a browse in pieces,
// so every continuation point is followed (the session already splits reads
// by the server's limits). Piece caps the references the server sends at a
// time; 0 leaves it to the server.
internal sealed class S7TreeLevel(ISession session, int limit, uint piece = 0)
{
    private const string GlobalDataBlocks = "DataBlocksGlobal";

    public async Task<PlcChildren> ReadAsync(NodeId? parent, CancellationToken ct)
    {
        NamespaceTable namespaces = session.NamespaceUris;
        if (parent is not { } holder)
        {
            int siemens = namespaces.GetIndex(SiemensNodes.Namespace);
            if (siemens < 0)
            {
                throw new ServiceResultException(StatusCodes.BadNodeIdUnknown);
            }

            (List<ReferenceDescription> blocks, bool cut) = await BrowseAsync(
                new NodeId(GlobalDataBlocks, (ushort)siemens), ReferenceTypeIds.Organizes, NodeClass.Object, BrowseDirection.Forward, ct);
            return new PlcChildren(
                [.. blocks.Select(block => new PlcNode(NameOf(block.BrowseName), SiemensNodes.TextOf(Local(block), namespaces), PlcNodeKind.Container, "DB"))],
                cut);
        }

        (List<ReferenceDescription> members, bool truncated) = await BrowseAsync(
            holder, ReferenceTypeIds.HasComponent, NodeClass.Variable, BrowseDirection.Forward, ct);
        if (members.Count == 0)
        {
            return new PlcChildren([], truncated);
        }

        List<NodeId> ids = [.. members.Select(Local)];
        ArrayOf<DataValue> shapes = await ReadAsync(
            [.. ids.SelectMany(id => ShapeAttributes.Select(attribute => new ReadValueId { NodeId = id, AttributeId = attribute }))],
            ct);

        var dataTypes = new NodeId[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            dataTypes[i] = shapes[i * 3].WrappedValue.TryGetValue(out NodeId dataType) ? dataType : NodeId.Null;
        }

        Dictionary<NodeId, DataTypeFacts> facts = await DescribeAsync(dataTypes.Distinct(), ct);
        Lengths lengths = await LengthsWithinAsync(holder, ct);

        var nodes = new List<PlcNode>(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            string name = NameOf(members[i].BrowseName);
            NodeId dataType = dataTypes[i];
            DataTypeFacts described = facts.GetValueOrDefault(dataType, DataTypeFacts.Unknown);
            int valueRank = shapes[(i * 3) + 1].WrappedValue.TryGetValue(out int rank) ? rank : ValueRanks.Scalar;
            uint[]? dimensions = shapes[(i * 3) + 2].WrappedValue.TryGetValue(out ArrayOf<uint> lengthsOf) ? lengthsOf.ToArray() : null;

            S7Shape shape = S7DataTypes.Shape(dataType, valueRank, dimensions, described.Fields is not null, namespaces);
            SiemensType? single = S7DataTypes.Of(dataType, namespaces);
            string typeName = shape.Kind is PlcNodeKind.Structure || single is null ? described.Name : single.Name;
            int? maxLength = shape.Type is { TakesLength: true } ? lengths.Of(name) : null;
            nodes.Add(new PlcNode(name, SiemensNodes.TextOf(ids[i], namespaces), shape.Kind, typeName, shape.Type, maxLength, shape.Elements));
        }

        return new PlcChildren(nodes, truncated);
    }

    private static readonly uint[] ShapeAttributes = [Attributes.DataType, Attributes.ValueRank, Attributes.ArrayDimensions];

    private static readonly uint[] TypeAttributes = [Attributes.BrowseName, Attributes.DataTypeDefinition];

    // The name of each data type, and the declared string lengths of its
    // fields when it is a structure (a structure with no string has an empty
    // set, which still says it is one).
    private async Task<Dictionary<NodeId, DataTypeFacts>> DescribeAsync(IEnumerable<NodeId> dataTypes, CancellationToken ct)
    {
        List<NodeId> distinct = [.. dataTypes.Where(id => !id.IsNull)];
        if (distinct.Count == 0)
        {
            return [];
        }

        ArrayOf<DataValue> values = await ReadAsync(
            [.. distinct.SelectMany(id => TypeAttributes.Select(attribute => new ReadValueId { NodeId = id, AttributeId = attribute }))],
            ct);

        var facts = new Dictionary<NodeId, DataTypeFacts>();
        for (int i = 0; i < distinct.Count; i++)
        {
            string name = values[i * 2].WrappedValue.TryGetValue(out QualifiedName browseName) ? NameOf(browseName) : distinct[i].ToString();
            Dictionary<string, int>? fields = values[(i * 2) + 1].WrappedValue.TryGetStructure<StructureDefinition>(out StructureDefinition? definition)
                ? definition.Fields.ToList()
                    .Where(field => field is { Name: not null, MaxStringLength: > 0 })
                    .ToDictionary(field => field.Name!, field => (int)field.MaxStringLength, StringComparer.Ordinal)
                : null;
            facts[distinct[i]] = new DataTypeFacts(name, fields);
        }

        return facts;
    }

    // The string lengths a node declares for what it holds. A structure
    // declares one per field. An array's elements all have its own length,
    // which the structure holding it declares. A data block declares none to
    // OPC UA: there it stays unknown.
    private async Task<Lengths> LengthsWithinAsync(NodeId parent, CancellationToken ct)
    {
        ArrayOf<DataValue> values = await ReadAsync(
            [
                new ReadValueId { NodeId = parent, AttributeId = Attributes.DataType },
                new ReadValueId { NodeId = parent, AttributeId = Attributes.ValueRank },
                new ReadValueId { NodeId = parent, AttributeId = Attributes.BrowseName }
            ],
            ct);
        if (!values[0].WrappedValue.TryGetValue(out NodeId _))
        {
            return Lengths.None;
        }

        if (values[1].WrappedValue.TryGetValue(out int rank) && rank >= ValueRanks.OneDimension)
        {
            if (!values[2].WrappedValue.TryGetValue(out QualifiedName name))
            {
                return Lengths.None;
            }

            (List<ReferenceDescription> holders, _) = await BrowseAsync(
                parent, ReferenceTypeIds.HasComponent, NodeClass.Variable, BrowseDirection.Inverse, ct);
            if (holders.Count == 0)
            {
                return Lengths.None;
            }

            Lengths holder = await FieldsOfAsync(Local(holders[0]), ct);
            return Lengths.All(holder.Of(NameOf(name)));
        }

        return await FieldsOfAsync(parent, ct);
    }

    private async Task<Lengths> FieldsOfAsync(NodeId holder, CancellationToken ct)
    {
        ArrayOf<DataValue> values = await ReadAsync([new ReadValueId { NodeId = holder, AttributeId = Attributes.DataType }], ct);
        if (!values[0].WrappedValue.TryGetValue(out NodeId dataType))
        {
            return Lengths.None;
        }

        Dictionary<NodeId, DataTypeFacts> facts = await DescribeAsync([dataType], ct);
        return facts.TryGetValue(dataType, out DataTypeFacts? described) && described.Fields is { } fields
            ? Lengths.ByName(fields)
            : Lengths.None;
    }

    // Stops collecting once past the limit and lets the server forget the
    // rest, so a huge array costs neither memory here nor a continuation
    // point left open there.
    private async Task<(List<ReferenceDescription> Found, bool Truncated)> BrowseAsync(
        NodeId node, NodeId referenceType, NodeClass nodeClass, BrowseDirection direction, CancellationToken ct)
    {
        var found = new List<ReferenceDescription>();
        (_, ByteString continuation, ArrayOf<ReferenceDescription> references) = await session.BrowseAsync(
            null, null, node, piece, direction, referenceType, true, (uint)nodeClass, ct);
        found.AddRange(references);
        while (!continuation.IsEmpty)
        {
            if (found.Count > limit)
            {
                await session.BrowseNextAsync(null, true, continuation, ct);
                break;
            }

            (_, continuation, references) = await session.BrowseNextAsync(null, false, continuation, ct);
            found.AddRange(references);
        }

        bool truncated = found.Count > limit;
        if (truncated)
        {
            found.RemoveRange(limit, found.Count - limit);
        }

        return (found, truncated);
    }

    private async Task<ArrayOf<DataValue>> ReadAsync(ArrayOf<ReadValueId> request, CancellationToken ct)
    {
        ReadResponse response = await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, ct);
        return response.Results;
    }

    private static string NameOf(QualifiedName name) => name.Name ?? string.Empty;

    private NodeId Local(ReferenceDescription reference) => ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris);

    private sealed record DataTypeFacts(string Name, Dictionary<string, int>? Fields)
    {
        public static readonly DataTypeFacts Unknown = new("?", null);
    }

    private sealed class Lengths(Func<string, int?> of)
    {
        public static readonly Lengths None = new(_ => null);

        public int? Of(string name) => of(name);

        public static Lengths ByName(Dictionary<string, int> fields) => new(name => fields.TryGetValue(name, out int length) ? length : null);

        public static Lengths All(int? length) => new(_ => length);
    }
}
