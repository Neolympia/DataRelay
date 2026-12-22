using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// PROFINET as the catalog lists it: the devices on a cable, found with DCP's
// "Identify All", and the one at an address, found with a lookup in its
// endpoint mapper; neither changes anything in them. A standard of many
// makers, so its bridges read which devices are of their controller
// (IProfinetBridge).
public sealed class ProfinetProbe : IDeviceProbe
{
    // Its name in the catalog, which its bridges name it by.
    public const string ProbeName = "profinet";

    public string Name => ProbeName;

    public string Label => "piece.profinet";

    public string Title => "PROFINET";

    public IReadOnlyList<SectionField> Fields => [];

    public IReadOnlyList<ProbeObstacle> Obstacles =>
        [FrameAccess.NpcapMissing, FrameAccess.NpcapRefused, FrameAccess.RawSocketsRefused, FrameAccess.OtherSystem];

    public IRunningProbe Start(ProbeStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        return new RunningProfinet(this, start.Bridges, FrameAccess.OfThisSystem(), RunningProfinet.ListenTime);
    }
}
