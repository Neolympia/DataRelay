using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// Which way this system gives frames, and every reason it may give none.
// The codes' texts are in web/src/i18n/en.ts.
internal static class FrameAccess
{
    public static readonly ProbeObstacle NpcapMissing = new(
        "config.probe.npcapMissing", "piece.profinet.npcapMissing", "Npcap is not installed on this computer; on Windows, PROFINET DCP needs it.");

    public static readonly ProbeObstacle NpcapRefused = new(
        "config.probe.npcapRefused", "piece.profinet.npcapRefused", "Npcap shows no network to DataRelay; it may be limited to administrators.");

    public static readonly ProbeObstacle RawSocketsRefused = new(
        "config.probe.rawSocketsRefused", "piece.profinet.rawSocketsRefused", "The system refuses DataRelay raw network access; on Linux, PROFINET DCP needs CAP_NET_RAW.");

    public static readonly ProbeObstacle OtherSystem = new(
        "config.probe.otherSystem", "piece.profinet.otherSystem", "PROFINET DCP works on Windows and Linux only.");

    public static IFrameAccess OfThisSystem() =>
        OperatingSystem.IsWindows() ? new NpcapAccess()
        : OperatingSystem.IsLinux() ? new PacketSocketAccess()
        : new NoFrames();

    private sealed class NoFrames : IFrameAccess
    {
        public ProbeObstacle? Obstacle() => OtherSystem;

        public IFrameChannel? Open(ProbeLink link) => null;
    }
}
