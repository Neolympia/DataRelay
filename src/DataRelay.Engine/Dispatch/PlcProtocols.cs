using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Dispatch;

// The protocols at work, as EngineSetup registers them, and the one place
// a station's protocol is put to work: the one its PlcLink holds, once per
// session, never at each run.
public sealed class PlcProtocols : IPlcSessionFactory
{
    private readonly Dictionary<IPlcProtocol, IRunningProtocol> _byProtocol;

    public PlcProtocols(IEnumerable<IRunningProtocol> protocols)
    {
        ArgumentNullException.ThrowIfNull(protocols);

        All = [.. protocols];

        // Two at work for one protocol would leave its stations to whichever
        // came first, by the order of registration.
        _byProtocol = new Dictionary<IPlcProtocol, IRunningProtocol>(ReferenceEqualityComparer.Instance);
        foreach (IRunningProtocol running in All)
        {
            if (!_byProtocol.TryAdd(running.Protocol, running))
            {
                throw new ArgumentException($"Protocol '{running.Protocol.Name}' is at work twice.", nameof(protocols));
            }
        }
    }

    internal IReadOnlyList<IRunningProtocol> All { get; }

    // The protocol of the catalog at work, to tell what it offers beside its
    // sessions; null for one the engine was not prepared with.
    public IRunningProtocol? Of(IPlcProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);

        return _byProtocol.GetValueOrDefault(protocol);
    }

    // A validated station's protocol is one of the catalog the engine was
    // prepared with, so a missing one is a registration forgotten, not a
    // station's fault.
    private IRunningProtocol For(PlcLink plc) =>
        _byProtocol.TryGetValue(plc.Protocol, out IRunningProtocol? running)
            ? running
            : throw new InvalidOperationException($"Protocol '{plc.Protocol.Name}' is not at work.");

    public Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);

        return For(plc).Sessions.ConnectAsync(plc, ct);
    }

    // Null when the PLC's protocol cannot browse it.
    public IPlcBrowser? BrowserFor(PlcLink plc)
    {
        ArgumentNullException.ThrowIfNull(plc);

        return For(plc).Browser;
    }

    // Null when the PLC's protocol cannot find a text's length.
    public IPlcLengthProbe? LengthProbeFor(PlcLink plc)
    {
        ArgumentNullException.ThrowIfNull(plc);

        return For(plc).LengthProbe;
    }
}
