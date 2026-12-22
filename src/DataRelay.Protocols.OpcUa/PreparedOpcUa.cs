using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Protocols.OpcUa;

// OPC UA prepared at the engine's start: the one client, its identity and
// trust stores loaded, waiting for the host that puts it to work. The client
// goes to the one protocol at work, which disposes it; until then it is
// disposed here.
internal sealed class PreparedOpcUa(IPlcProtocol protocol, OpcUaClient client, OpcUaDialects dialects) : IPreparedProtocol
{
    private int _handedOver;

    public IRunningProtocol Run(ILoggerFactory logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        // Two protocols at work on one client would each dispose it, the
        // first ending the other's sessions and trust stores.
        if (Interlocked.Exchange(ref _handedOver, 1) != 0)
        {
            throw new InvalidOperationException("The OPC UA client has already been put to work, or disposed.");
        }

        return new RunningOpcUa(protocol, client, dialects, logging.CreateLogger<PlcCertificateStores>());
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _handedOver, 1) == 0)
        {
            client.Dispose();
        }
    }
}
