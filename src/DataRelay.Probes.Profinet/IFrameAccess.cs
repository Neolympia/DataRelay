using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// Whole Ethernet frames on this computer's networks, as its system lets a
// program send and receive them.
internal interface IFrameAccess
{
    // What keeps the system from giving them now; null when nothing does.
    ProbeObstacle? Obstacle();

    // Null when that network cannot be opened: it is gone, or is no Ethernet.
    IFrameChannel? Open(ProbeLink link);
}
