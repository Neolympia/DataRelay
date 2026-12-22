using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa.Siemens;

// How an S7-1500's OPC UA server lays out and carries a Siemens station's
// tags: the bridge between the Siemens controller, whose types it names as
// the controller's own objects, and OPC UA. It only encodes; which values a
// type admits is the controller's to say.
public sealed class SiemensDialect : IOpcUaDialect
{
    public static readonly SiemensDialect Instance = new();

    private SiemensDialect()
    {
    }

    public string Protocol => OpcUaLinkConfig.Section;

    public string Controller => SiemensController.Instance.Name;

    // Where an S7-1500 sets how many nodes its server registers: in TIA
    // Portal, which only a Siemens CPU is configured with.
    public string NodesByNameWarning => "warning.siemens.nodesByName";

    public IReadOnlyList<string> Warnings => [NodesByNameWarning];

    public ExpandedNodeId NodeOf(string address) => SiemensNodes.Of(address);

    public ExpandedNodeId? NodeOfText(string text) =>
        SiemensController.Instance.Canonical(text) is { } address ? SiemensNodes.Of(address) : null;

    public int MostBytes => RequestSizes.MostBytes;

    public List<TagPiece[]> Split(IReadOnlyList<PlcTag> tags, int mostBytes) => RequestSizes.Split(tags, mostBytes);

    public string? Range(PlcTag tag) => S7Arrays.Range(tag);

    public object? FromServer(Variant value, PlcTag tag, string what, int first) => S7Arrays.FromServer(value, tag, what, first);

    public Variant ToServer(object value, PlcTag tag, string what, int first) => S7Arrays.ToServer(value, tag, what, first);

    public Array Slice(object value, PlcTag whole, int offset, int count, string what) => S7Arrays.Slice(value, whole, offset, count, what);

    public Array Join(Array? whole, Array slice, int elements, int offset) => S7Arrays.Join(whole, slice, elements, offset);

    public async Task<PlcBrowse> ChildrenAsync(ISession session, NodeId? parent, int limit, CancellationToken ct) =>
        await new S7TreeLevel(session, limit).ReadAsync(parent, ct);

    public PlcType? PlcTypeOf(NodeId dataType, NamespaceTable namespaces) =>
        S7DataTypes.Of(dataType, namespaces);

    public string ProbeRange => S7StringLength.ProbeRange;

    public Task<PlcBrowse> FindStringLengthAsync(int ceiling, Func<int, CancellationToken, Task<StatusCode>> probe, CancellationToken ct) =>
        S7StringLength.FindAsync(ceiling, probe, ct);
}
