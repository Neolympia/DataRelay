namespace DataRelay.Engine.Pieces;

// Listening on the cable of one of this computer's networks, for devices
// that answer below the addresses, those with no address or the wrong one
// included. That takes frames a system may keep from a program, so it says
// first whether it can. A cancellation comes out as one, and Wait says how
// long it listens.
public interface ILinkProbing
{
    TimeSpan Wait { get; }

    // What keeps it from listening on this computer now; null when nothing
    // does.
    ProbeObstacle? Obstacle();

    Task<IReadOnlyList<FoundDevice>> OnAsync(ProbeLink link, IReadOnlyDictionary<string, string> fields, CancellationToken ct);
}
