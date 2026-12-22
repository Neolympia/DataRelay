using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa;

// What one kind of controller's OPC UA server does its own way: where its
// tags are, how their values look on the wire, how much one request may
// carry, how its tree reads. It is OPC UA's bridge to that controller, in
// the catalog; the client picks one per session, when it opens, from the
// station's controller (OpcUaDialects), and every request after that asks
// the same one.
public interface IOpcUaDialect : IBridge
{
    // The code of the warning a session raises when the server left some of
    // its tags addressed by name, with their count as "count": what mends it
    // is the controller's own setting. One of its Warnings.
    string NodesByNameWarning { get; }

    // The node of a tag, as the controller accepted its address.
    ExpandedNodeId NodeOf(string address);

    // The node a text names, when it is an address of this controller; null
    // lets the caller read it as a node id written in full.
    ExpandedNodeId? NodeOfText(string text);

    // The most bytes of values one request carries, and the requests a list
    // of tags is split into to keep within it.
    int MostBytes { get; }

    List<TagPiece[]> Split(IReadOnlyList<PlcTag> tags, int mostBytes);

    // The index range of a tag or a slice of it, null for a single value.
    string? Range(PlcTag tag);

    // A value just read, as the transaction holds it. First is where a slice
    // of a longer tag begins, so an error names the element as the tag
    // counts it.
    object? FromServer(Variant value, PlcTag tag, string what, int first);

    // A value about to be written, as the server takes it.
    Variant ToServer(object value, PlcTag tag, string what, int first);

    // The elements of a value about to be written that one slice of its tag
    // carries, and a slice just read put in its place in the whole.
    Array Slice(object value, PlcTag whole, int offset, int count, string what);

    Array Join(Array? whole, Array slice, int elements, int offset);

    // One level of the PLC's tree: with no parent, the top level its tags
    // start from.
    Task<PlcBrowse> ChildrenAsync(ISession session, NodeId? parent, int limit, CancellationToken ct);

    // The type a node's data type is, or null when it is none a tag can be.
    PlcType? PlcTypeOf(NodeId dataType, NamespaceTable namespaces);

    // A text's declared length, found through writes the PLC refuses, each
    // made by probe with the index range ProbeRange.
    string ProbeRange { get; }

    Task<PlcBrowse> FindStringLengthAsync(int ceiling, Func<int, CancellationToken, Task<StatusCode>> probe, CancellationToken ct);
}
