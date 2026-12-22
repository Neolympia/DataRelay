namespace DataRelay.Engine.Pieces;

// What a PLC holds, for the editor to pick tags from, one level at a time.
// Never changes the PLC. A cancellation comes out as one: the waits say how
// long the protocol needs, the caller enforces them, and a wait that ran out
// is not an answer.
public interface IPlcBrowser
{
    // How long the PLC's endpoint may take to say it is there.
    TimeSpan ReachWait { get; }

    // How long one level of the tree may take, connecting included.
    TimeSpan BrowseWait { get; }

    // Whether the PLC's endpoint takes a connection at all, without opening
    // a session: a controller has only a few, which its HMI and SCADA need
    // too.
    Task<bool> IsReachableAsync(PlcLink plc, CancellationToken ct);

    // The children of a node: with no node, the top level of what the PLC
    // offers; of a node with more than limit, the first limit of them.
    Task<PlcBrowse> ChildrenAsync(PlcLink plc, string? address, int limit, CancellationToken ct);
}
