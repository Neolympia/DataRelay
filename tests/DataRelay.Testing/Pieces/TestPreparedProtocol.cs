using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Testing;

// A protocol prepared at a start, putting to work the protocol given, and
// remembering whether it was disposed.
public sealed class TestPreparedProtocol(IRunningProtocol running) : IPreparedProtocol
{
    public bool Disposed { get; private set; }

    public IRunningProtocol Run(ILoggerFactory logging) => running;

    public void Dispose() => Disposed = true;
}
