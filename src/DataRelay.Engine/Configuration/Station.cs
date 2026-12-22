using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;

namespace DataRelay.Engine.Configuration;

// A station that has already cleared validation. Reaching this type means the
// PLC is reached over a connection its protocol accepts, by a protocol that
// speaks to its controller, every literal has been converted to its CLR
// type, and no transaction is addressable by an ambiguous name, so nothing
// downstream needs to re-check any of it. Its PLC is held as the link a
// session is opened with, so every connection hands over the same one.
public sealed record Station(
    PlcLink Plc,
    DatabaseLink Database,
    PhaseTimeouts Timeouts,
    IReadOnlyList<TransactionProgram> Transactions,
    int MaxConcurrentExecutions)
{
    public string Name => Plc.StationName;

    public IController Controller => Plc.Controller;

    public IPlcProtocol Protocol => Plc.Protocol;

    public PlcConnection PlcConnection => Plc.Connection;

    // Whether the two can share one running station: same PLC of the same kind,
    // reached the same way, same database, and the same station-wide settings every
    // transaction depends on. When they can, a change is applied transaction
    // by transaction and the ones that did not change are left alone; when
    // they cannot, the station has to start over.
    public bool SharesStationSettingsWith(Station other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)
            && Controller == other.Controller
            && Protocol == other.Protocol
            && PlcConnection == other.PlcConnection
            && Database == other.Database
            && MaxConcurrentExecutions == other.MaxConcurrentExecutions;
    }
}
