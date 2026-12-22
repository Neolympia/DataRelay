namespace DataRelay.Engine.Pieces;

// What browsing a node of a PLC gave. A PLC that does not answer is never an
// empty node.
public abstract record PlcBrowse;

// The children in the order the PLC lists them. Truncated says the node has
// more than the browse asked for, and only that many came back. The
// list is compared by content, since a record would compare it by reference.
public sealed record PlcChildren(IReadOnlyList<PlcNode> Nodes, bool Truncated) : PlcBrowse
{
    public bool Equals(PlcChildren? other) => other is not null && Truncated == other.Truncated && Nodes.SequenceEqual(other.Nodes);

    public override int GetHashCode() => Nodes.Count;
}

// The PLC has no node by that id, or the id is not one.
public sealed record PlcNodeUnknown : PlcBrowse;

// The length a text declares, and how many writes, all refused,
// it took to find.
public sealed record PlcStringLength(int Length, int Probes) : PlcBrowse;

// Why a string's length was not found; Detail names the node's type or the
// PLC's answer that stopped the search.
public sealed record PlcLengthUnknown(PlcLengthFailure Failure, string Detail, int Probes) : PlcBrowse;

// The PLC could not be reached, refused its certificate or the session;
// Detail says which, without any credential.
public sealed record PlcUnreachable(string Detail) : PlcBrowse;
