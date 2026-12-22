using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Snmp;

// The SNMP probe at work: it reads the agent at an address and gives back
// the device it is and the neighbours it lists, each as the first bridge
// that recognises it reads it; everything else is left out.
internal sealed class RunningSnmp : IRunningProbe, IAddressProbing
{
    // How long the walks after the first answer may go on: each request
    // waits SnmpSession.AnswerWait at most, so a request begun at the last
    // moment still ends before Wait.
    internal static readonly TimeSpan ReadTime = TimeSpan.FromSeconds(3);

    private readonly SnmpProbe _probe;
    private readonly IReadOnlyList<ISnmpBridge> _bridges;
    private readonly int _port;

    public RunningSnmp(SnmpProbe probe, IEnumerable<IProbeBridge> bridges, int port)
    {
        _probe = probe;
        _port = port;

        // A bridge that is no SNMP bridge could not read what agents say.
        _bridges = [.. bridges.Select(bridge => bridge as ISnmpBridge
            ?? throw new ArgumentException($"The bridge of controller '{bridge.Controller}' is no SNMP bridge.", nameof(bridges)))];
    }

    public IDeviceProbe Probe => _probe;

    public IAddressProbing? Addresses => this;

    public ILinkProbing? Links => null;

    public TimeSpan Wait => ReadTime + SnmpSession.AnswerWait + TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<FoundDevice>> AtAsync(IPAddress address, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(fields);

        string community = fields.GetValueOrDefault(_probe.Community.Key) is { Length: > 0 } typed ? typed : _probe.Community.Unset;
        using var session = new SnmpSession(new IPEndPoint(address, _port), community);
        using var timeUp = new CancellationTokenSource(ReadTime);
        SnmpAgent? agent = await AgentReader.ReadAsync(session, address, timeUp.Token, ct);
        return agent is null ? [] : Devices(agent, address);
    }

    private List<FoundDevice> Devices(SnmpAgent agent, IPAddress address)
    {
        List<FoundDevice> found = [];
        (ISnmpBridge Bridge, FoundDevice Device)? itself = Recognise(agent.System);
        if (itself is { Device: var device })
        {
            found.Add(device with { Address = address, Mac = agent.Mac, OtherMacs = [.. agent.Macs.Where(mac => !mac.Equals(agent.Mac))] });
        }

        // Whose neighbour a device is: the agent as a person would know it.
        string neighbourOf = itself?.Device.Name ?? agent.System.Name ?? address.ToString();
        foreach (SnmpNeighbour neighbour in agent.Neighbours)
        {
            if (Recognise(neighbour.System) is not { Device: var seen })
            {
                continue;
            }

            string? port = agent.Ports.TryGetValue(neighbour.LocalPort, out SnmpPort? local)
                ? itself?.Bridge.PortName(local) ?? local.Description ?? local.Id
                : null;
            found.Add(seen with { Address = neighbour.Address, Mac = neighbour.Mac, NeighbourOf = neighbourOf, NeighbourPort = port });
        }

        return found;
    }

    private (ISnmpBridge Bridge, FoundDevice Device)? Recognise(SnmpSystem system)
    {
        foreach (ISnmpBridge bridge in _bridges)
        {
            if (bridge.Recognise(system) is { } device)
            {
                return (bridge, device);
            }
        }

        return null;
    }
}
