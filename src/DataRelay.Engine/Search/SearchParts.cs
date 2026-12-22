using System.Net;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Search;

// What every search is made with.
internal sealed record SearchParts(
    PieceCatalog Catalog,
    IReadOnlyList<IRunningProbe> Probes,
    PlcProtocols Protocols,
    IComputerNetworks Networks,
    IMacTable Macs,
    SearchPace Pace,
    TimeProvider Clock,
    Func<string, CancellationToken, Task<IPAddress[]>> Resolve,
    ILogger Logger);
