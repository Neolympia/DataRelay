using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa;

// The dialects the protocol is handed at the engine's start, its bridges in
// the catalog, each naming its controller: the catalog lets a station pair a
// controller with OPC UA only through one, so a station whose controller has
// none is refused by validation and never reaches here.
internal sealed class OpcUaDialects
{
    private readonly IReadOnlyList<IOpcUaDialect> _all;

    public OpcUaDialects(IEnumerable<IBridge> bridges)
    {
        ArgumentNullException.ThrowIfNull(bridges);

        // A bridge that is no dialect could say nothing of how its
        // controller's server lays out its tags.
        _all = [.. bridges.Select(bridge => bridge as IOpcUaDialect
            ?? throw new ArgumentException($"The bridge of controller '{bridge.Controller}' is no OPC UA dialect.", nameof(bridges)))];
    }

    public IOpcUaDialect For(IController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        return _all.FirstOrDefault(dialect => dialect.Controller == controller.Name)
            ?? throw new ArgumentException($"No OPC UA dialect speaks to a {controller.Name} PLC.", nameof(controller));
    }
}
