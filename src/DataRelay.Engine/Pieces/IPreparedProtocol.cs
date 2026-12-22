using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Pieces;

// A protocol prepared at the engine's start, before any host is built: what
// it opened is its own until a host puts it to work, or until it is disposed
// when no host ever does.
public interface IPreparedProtocol : IDisposable
{
    // The protocol at work in the host, logging through the host's own
    // loggers; from then on it owns what was prepared, the host's container
    // disposes it, and disposing the prepared protocol does nothing. Asked
    // once.
    IRunningProtocol Run(ILoggerFactory logging);
}
