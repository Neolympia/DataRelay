namespace DataRelay.Engine.Pieces;

// A way of finding out which devices there are, as the catalog lists it: what
// answers at an address, or what is on the cable of one of this computer's
// networks. A standard many makers speak is no part of a controller, so it is
// a piece of its own; what one controller's devices say through it is read
// by a bridge between the two (IProbeBridge), handed over when the probe is
// started. It only reads: a search goes over plant networks, where a write
// could change a PLC.
public interface IDeviceProbe : IPiece
{
    // What a person types for a search, in the order shown, such as a
    // password of reading; kept for that search alone, never stored.
    IReadOnlyList<SectionField> Fields { get; }

    // All that may keep it from listening on a cable, whatever this computer
    // is; their codes are its Codes.
    IReadOnlyList<ProbeObstacle> Obstacles { get; }

    IReadOnlyList<string> IPiece.Codes => [.. Obstacles.Select(obstacle => obstacle.Code)];

    // The probe ready to search, reading what it finds through the bridges
    // that name it; asked once, by the host that searches.
    IRunningProbe Start(ProbeStart start);
}
