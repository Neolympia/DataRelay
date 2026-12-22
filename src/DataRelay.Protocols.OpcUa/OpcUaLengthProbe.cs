using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa;

// Finds a text's declared length, which OPC UA does not expose for a text
// at the top of a container, in a session of its own: the dialect of the PLC's
// controller says how the PLC refuses a write too long for it.
internal sealed class OpcUaLengthProbe(OpcUaClient client, OpcUaDialects dialects) : IPlcLengthProbe
{
    private readonly BrowseCalls _calls = new(client);

    public TimeSpan Wait => BrowseCalls.Wait;

    public Task<PlcBrowse> StringLengthAsync(PlcLink plc, string address, Action probing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(probing);

        IOpcUaDialect dialect = dialects.For(plc.Controller);
        return BrowseCalls.TryParse(dialect, address, out ExpandedNodeId wanted)
            ? _calls.InSessionAsync(plc, wanted, (session, node, token) => StringLengthOfAsync(dialect, session, node!.Value, probing, token), ct)
            : Task.FromResult<PlcBrowse>(new PlcNodeUnknown());
    }

    // Only a single, writable text is probed: anything else, or
    // a node the PLC will not describe, is said without a write being sent.
    private static async Task<PlcBrowse> StringLengthOfAsync(
        IOpcUaDialect dialect, ISession session, NodeId node, Action probing, CancellationToken ct)
    {
        ArrayOf<ReadValueId> request =
        [
            new ReadValueId { NodeId = node, AttributeId = Attributes.DataType },
            new ReadValueId { NodeId = node, AttributeId = Attributes.ValueRank },
            new ReadValueId { NodeId = node, AttributeId = Attributes.UserAccessLevel }
        ];
        ArrayOf<DataValue> facts = (await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, ct)).Results;
        if (BrowseCalls.IsUnknownNode(facts[0].StatusCode))
        {
            return new PlcNodeUnknown();
        }

        if (facts.Find(fact => fact.IsBad) is { IsBad: true, StatusCode: var refusal })
        {
            return new PlcLengthUnknown(PlcLengthFailure.Unanswered, refusal.SymbolicId ?? refusal.ToString(), 0);
        }

        NodeId dataType = facts[0].WrappedValue.TryGetValue(out NodeId named) ? named : NodeId.Null;
        PlcType? type = dialect.PlcTypeOf(dataType, session.NamespaceUris);
        if (type is not { TakesLength: true } || !facts[1].WrappedValue.TryGetValue(out int rank) || rank != ValueRanks.Scalar)
        {
            return new PlcLengthUnknown(PlcLengthFailure.NotAString, type?.Name ?? dataType.ToString(), 0);
        }

        if (!facts[2].WrappedValue.TryGetValue(out byte access) || (access & AccessLevels.CurrentWrite) == 0)
        {
            return new PlcLengthUnknown(PlcLengthFailure.NotWritable, type.Name, 0);
        }

        // Probing needs a length the PLC is sure to refuse beyond.
        if (type.LongestText is not { } ceiling)
        {
            return new PlcLengthUnknown(PlcLengthFailure.Unanswered, $"{type}: the controller sets no ceiling to probe up to", 0);
        }

        return await dialect.FindStringLengthAsync(ceiling, async (length, token) =>
        {
            probing();
            WriteResponse response = await session.WriteAsync(
                null,
                [
                    new WriteValue
                    {
                        NodeId = node,
                        AttributeId = Attributes.Value,
                        IndexRange = dialect.ProbeRange,
                        Value = new DataValue(Variant.From(new string('x', length)))
                    }
                ],
                token);
            return response.Results[0];
        }, ct);
    }
}
