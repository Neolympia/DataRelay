using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Pieces;

// What a probe is started with: its bridges, one for each controller whose
// devices it can tell apart, and the logging of the host that searches.
public sealed record ProbeStart(IReadOnlyList<IProbeBridge> Bridges, ILoggerFactory Logging);
