using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Snmp;

// SNMP as the catalog lists it: what answers at an address, over UDP 161,
// read only. A standard of every maker, so its bridges read which devices
// are of their controller (ISnmpBridge).
public sealed class SnmpProbe : IDeviceProbe
{
    // The port SNMP agents answer on (RFC 1157).
    internal const int AgentPort = 161;

    // Its name in the catalog, which its bridges name it by.
    public const string ProbeName = "snmp";

    public string Name => ProbeName;

    public string Label => "piece.snmp";

    public string Title => "SNMP";

    // The community is the password of reading; "public" is what agents
    // answer when nobody changed it.
    public SectionField Community { get; } = new("community", "piece.snmp.community", "piece.snmp.communityHint", [], "public");

    public IReadOnlyList<SectionField> Fields => [Community];

    // It asks addresses alone, which every system allows.
    public IReadOnlyList<ProbeObstacle> Obstacles => [];

    public IRunningProbe Start(ProbeStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        return new RunningSnmp(this, start.Bridges, AgentPort);
    }
}
