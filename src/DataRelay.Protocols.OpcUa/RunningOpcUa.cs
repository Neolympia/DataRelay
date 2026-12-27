using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Protocols.OpcUa;

// OPC UA at work: the client's sessions, each in the dialect of its
// station's controller, a browser, a probe of texts' lengths, the
// certificate stores and a knock at an address, all on the one client,
// which it owns. Disposed with the container that made it, which ends the
// stores' lock and lets go of the client's certificates with it.
internal sealed class RunningOpcUa(IPlcProtocol protocol, OpcUaClient client, OpcUaDialects dialects, ILogger<PlcCertificateStores> logger) : IRunningProtocol, IPlcSessionFactory, IDisposable
{
    private readonly PlcCertificateStores _certificates = new(client, logger);
    private readonly BrowseCalls _looks = new(client);

    public IPlcProtocol Protocol => protocol;

    public IPlcSessionFactory Sessions => this;

    public IPlcBrowser Browser => field ??= new OpcUaPlcBrowser(_looks, dialects);

    public IPlcLengthProbe LengthProbe => field ??= new OpcUaLengthProbe(_looks, dialects);

    public IPlcCertificates Certificates => _certificates;

    public IOwnCertificates OwnCertificates { get; } = new OwnCertificateStore(client);

    public IPlcKnock Knock { get; } = new OpcUaKnock(client);

    public Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);

        return client.ConnectAsync(plc, dialects.For(plc.Controller), ct);
    }

    public void Dispose()
    {
        _certificates.Dispose();
        client.Dispose();
    }
}
