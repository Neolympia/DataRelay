using System.Collections.Concurrent;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Protocols.OpcUa;
using DataRelay.Protocols.OpcUa.Siemens;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Opc.Ua.Security.Certificates;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The OPC UA server of an S7-1500, named by an environment variable, with the
// data blocks of BenchTags loaded. Without the variable the tests that need
// it are skipped, since no PLC is there to test against; with it, a PLC that
// does not answer fails them, so a broken bench is never mistaken for a
// missing one. Certificates go into a throwaway PKI folder so leftovers from
// an interrupted run can never be mistaken for trusted ones.
public sealed class S7PlcFixture : IAsyncLifetime
{
    public const string EndpointVariable = "DATARELAY_TEST_OPCUA_ENDPOINT";

    // The bench's dialect, as EngineSetup registers it: the bench is an
    // S7-1500.
    internal static readonly OpcUaDialects Dialects = new([SiemensDialect.Instance]);

    private readonly string _pkiRoot = Path.Combine(
        Path.GetTempPath(),
        "DataRelaySmokeTests",
        Guid.NewGuid().ToString("N"));

    private readonly ConcurrentBag<OpcUaClient> _clients = [];

    private readonly ITelemetryContext _telemetry = DefaultTelemetry.Create(_ => { });

    private readonly string? _endpointUrl = Environment.GetEnvironmentVariable(EndpointVariable) is { Length: > 0 } url ? url : null;

    public string EndpointUrl => _endpointUrl ?? throw new InvalidOperationException($"{EndpointVariable} is not set.");

    // The PLC's own certificate, as its discovery endpoint announces it, for a
    // client to place in its trusted store the way an operator would.
    public Certificate Certificate { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        if (_endpointUrl is null)
        {
            return;
        }

        using DiscoveryClient discovery = await DiscoveryClient.CreateAsync(
            new Uri(EndpointUrl),
            EndpointConfiguration.Create(),
            _telemetry);

        ArrayOf<EndpointDescription> endpoints = await discovery.GetEndpointsAsync(default);
        Certificate = Certificate.FromRawData(endpoints.Find(endpoint => endpoint.SecurityMode == MessageSecurityMode.SignAndEncrypt).ServerCertificate.ToArray());
    }

    // Called first by every test that talks to the PLC.
    public void SkipWhenAbsent() =>
        Assert.SkipWhen(_endpointUrl is null, $"No PLC to test against: {EndpointVariable} is not set.");

    // An engine client with its own throwaway PKI. Trusting the PLC is what
    // an operator does by moving a certificate from rejected/ to trusted/;
    // not trusting it lets a test prove the refusal.
    public async Task<OpcUaClient> CreateClientAsync(bool trustServer, CancellationToken ct, ILoggerFactory? loggers = null)
    {
        string pki = Path.Combine(_pkiRoot, $"engine-{Guid.NewGuid():N}");
        OpcUaClient client = await OpcUaClient.CreateAsync(new OpcUaClientOptions(pki), new Secret("a throwaway key password"), loggers ?? NullLoggerFactory.Instance, ct);
        _clients.Add(client);

        if (trustServer)
        {
            using ICertificateStore trusted = client.Configuration.SecurityConfiguration.TrustedPeerCertificates.OpenStore(_telemetry);
            await trusted.AddAsync(Certificate, ct: ct);
        }

        return client;
    }

    public Task<OpcUaClient> CreateTrustingClientAsync(CancellationToken ct) => CreateClientAsync(trustServer: true, ct);

    // A session on the PLC through a client that trusts it, logging to
    // loggers when a test reads what the session chose.
    public async Task<IPlcSession> ConnectAsync(Station station, CancellationToken ct, ILoggerFactory? loggers = null)
    {
        OpcUaClient client = await CreateClientAsync(trustServer: true, ct, loggers);
        return await client.ConnectAsync(station.Plc, SiemensDialect.Instance, ct);
    }

    public ValueTask DisposeAsync()
    {
        Certificate?.Dispose();

        // Before their folders: what the stack still does in the background
        // would put them back.
        foreach (OpcUaClient client in _clients)
        {
            client.Dispose();
        }

        if (Directory.Exists(_pkiRoot))
        {
            Directory.Delete(_pkiRoot, recursive: true);
        }

        return ValueTask.CompletedTask;
    }
}
