using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using Opc.Ua.Security.Certificates;

namespace DataRelay.Protocols.OpcUa;

// The process-wide OPC UA client: one application identity, one certificate,
// one set of trust stores, shared by every station's session. Created once at
// startup because loading the certificate is the slow part.
public sealed partial class OpcUaClient : IDisposable
{
    private const string ApplicationName = "DataRelay.Engine";
    private const string ApplicationUri = "urn:datarelay:engine";
    private const uint SessionTimeoutMs = 30_000;

    private readonly ApplicationInstance _application;
    private readonly ApplicationConfiguration _configuration;
    private readonly ITelemetryContext _telemetry;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<OpcUaClient> _logger;
    private readonly CertificateUse _use = new();

    private OpcUaClient(
        ApplicationInstance application,
        ApplicationConfiguration configuration,
        ITelemetryContext telemetry,
        ILoggerFactory loggerFactory)
    {
        _application = application;
        _configuration = configuration;
        _telemetry = telemetry;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<OpcUaClient>();
    }

    // Lets go of the certificates the stack holds in memory, the engine's own
    // keys among them.
    public void Dispose() => _application.CertificateManager?.Dispose();

    // The use the engine's key password is drawn from the data key for
    // (IPieceSecrets.PasswordFor), which the protocol's name makes its own.
    public const string KeyPasswordUse = "private keys";

    public static async Task<OpcUaClient> CreateAsync(
        OpcUaClientOptions options,
        Secret keyPassword,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(keyPassword);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        var telemetry = new EngineTelemetry(loggerFactory);
        var application = new ApplicationInstance(telemetry)
        {
            ApplicationName = ApplicationName,
            ApplicationType = ApplicationType.Client
        };
        try
        {
            ArrayOf<CertificateIdentifier> certificates = ApplicationConfigurationBuilder.CreateDefaultApplicationCertificates(
                $"CN={ApplicationName}, O=DataRelay, DC=localhost",
                CertificateStoreType.Directory,
                options.PkiRoot);

            ILogger<OpcUaClient> logger = loggerFactory.CreateLogger<OpcUaClient>();
            if (KeysOfAnotherPassword.SetAside(options.PkiRoot, keyPassword, DateTime.UtcNow) is { } aside)
            {
                Log.OwnCertificateReplaced(logger, options.PkiRoot, aside);
            }

            var password = new KeyPasswordProvider(keyPassword);

            // AutoAccept stays off: a PLC certificate never seen before is
            // written to the rejected store and someone has to move it to
            // trusted. That is the Machinery Regulation's certificate
            // segregation, not an oversight. A PLC whose authority has no
            // revocation list here is refused too: nobody could tell whether
            // its certificate was withdrawn.
            ApplicationConfiguration configuration = await application
                .Build(ApplicationUri, "urn:datarelay:engine:product")
                .AsClient()
                .AddSecurityConfiguration(certificates, options.PkiRoot)
                .AddCertificatePasswordProvider(password)
                .SetAutoAcceptUntrustedCertificates(false)
                .SetRejectUnknownRevocationStatus(true)
                .CreateAsync(ct);

            bool hasCertificate = await application.CheckApplicationInstanceCertificatesAsync(silent: true, ct: ct);
            if (!hasCertificate)
            {
                throw new InvalidOperationException(
                    $"The engine's own OPC UA certificate could not be created or loaded under '{options.PkiRoot}'.");
            }

            KeysUnderAes256.Rewrite(options.PkiRoot, keyPassword, logger);

            return new OpcUaClient(application, configuration, telemetry, loggerFactory);
        }
        catch
        {
            await application.DisposeAsync();
            throw;
        }
    }

    public ApplicationConfiguration Configuration => _configuration;

    internal ITelemetryContext Telemetry => _telemetry;

    // Set with the other stores when the client is made.
    internal CertificateStoreIdentifier Rejected => _configuration.SecurityConfiguration.RejectedCertificateStore!;

    internal CertificateUse Use => _use;

    // A station's session, speaking the dialect of its controller's server.
    internal async Task<IPlcSession> ConnectAsync(PlcLink plc, IOpcUaDialect dialect, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);
        ArgumentNullException.ThrowIfNull(dialect);

        OpcUaPlcSession session = await OpenAsync(
            plc,
            $"DataRelay:{plc.StationName}",
            (opened, token) => OpcUaPlcSession.CreateAsync(opened, dialect, _telemetry, _loggerFactory.CreateLogger<OpcUaPlcSession>(), token),
            ct);
        OpcUaConnection opcUa = Over(plc);
        Log.Connected(_logger, plc.StationName, opcUa.Address, opcUa.SecurityPolicy);
        return session;
    }

    // A short session for browsing the PLC's tree, apart from the station's
    // own: the browse never shares its session, and never subscribes.
    internal Task<BrowseSession> OpenBrowseAsync(PlcLink plc, CancellationToken ct) =>
        OpenAsync(plc, $"DataRelay:{plc.StationName}:browse", (opened, _) => Task.FromResult(new BrowseSession(opened)), ct);

    // Reaching a controller can fail in as many exception types as there are
    // layers under it - DNS, sockets, TLS, the OPC UA stack itself. This
    // boundary's job is to turn all of them into one error the station can
    // act on; letting any through would take the whole process down. Wrap
    // turns the session into what it was opened for; the PLC's certificate
    // is tracked, and trust taken away ends it, whatever that is.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Every connection failure becomes TransactionException; cancellation is the only exception passed through.")]
    internal async Task<T> OpenAsync<T>(PlcLink plc, string sessionName, Func<ISession, CancellationToken, Task<T>> wrap, CancellationToken ct)
        where T : IWithdrawable, IAsyncDisposable
    {
        OpcUaConnection opcUa = Over(plc);
        string policyUri = OpcUaPolicies.Uri(opcUa.SecurityPolicy);
        try
        {
            EndpointDescription description = await FindEndpointAsync(opcUa.Endpoint, policyUri, ct);
            var endpoint = new ConfiguredEndpoint(null, description, EndpointConfiguration.Create(_configuration));

            ISession session;
            try
            {
                session = await new DefaultSessionFactory(_telemetry).CreateAsync(
                    _configuration,
                    endpoint,
                    updateBeforeConnect: false,
                    // A PLC's certificate rarely names the host it is reached
                    // by; trust rests on the certificate being in trusted/.
                    checkDomain: false,
                    sessionName,
                    SessionTimeoutMs,
                    identity: null,
                    preferredLocales: default,
                    ct);
            }
            catch (ServiceResultException ex) when (IsCertificateRefusal(ex))
            {
                await ParkRefusedAsync(description.ServerCertificate, plc.StationName);
                throw;
            }

            T? opened = default;
            try
            {
                opened = await wrap(session, ct);
                if (LeafThumbprint(description.ServerCertificate) is { } thumbprint)
                {
                    _use.Presented(plc.StationName, thumbprint);
                    _use.Opened(thumbprint, opened.SessionLost, opened.Withdraw);

                    // Trust taken away while this session was being made
                    // found nothing to end; it ends here instead.
                    if (!await IsTrustedAsync(thumbprint, ct))
                    {
                        opened.Withdraw();
                    }
                }

                return opened;
            }
            catch
            {
                // The session holds one of the few the PLC has, which its HMI
                // and SCADA need too; a station retrying every few seconds
                // would otherwise use them all up. Once wrapped, the session
                // is closed through its wrapper, which also ends it in the
                // count of open sessions.
                if (opened is not null)
                {
                    await opened.DisposeAsync();
                }
                else
                {
                    await CloseQuietlyAsync(session);
                }

                throw;
            }
        }
        catch (TransactionException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new TransactionException(
                new TransactionError(ErrorCode.PlcConnectFailed, $"{opcUa.Endpoint}: {ServerText.Of(ex)}"), ex);
        }
    }

    private static bool IsCertificateRefusal(ServiceResultException refusal) =>
        refusal.StatusCode == StatusCodes.BadCertificateUntrusted
        || refusal.StatusCode == StatusCodes.BadCertificateInvalid
        || refusal.StatusCode == StatusCodes.BadCertificateChainIncomplete;

    // A PLC certificate nobody has trusted yet is put in rejected/, where an
    // operator finds it and moves it to trusted/. The stack saves it too, but
    // in the background and giving up when its lock stays busy for five
    // seconds, which with many stations connecting at once, or a loaded
    // machine, left the operator nothing to find. Done here, it is
    // there by the time the refusal is reported.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Called while the refusal is on its way up; that is what the station must hear about, so a failure here is only logged.")]
    private async Task ParkRefusedAsync(ByteString certificate, string station)
    {
        if (certificate.IsEmpty)
        {
            return;
        }

        try
        {
            // The field may hold the PLC's certificate followed by those of
            // whoever signed it; the whole chain goes in, as the stack puts it,
            // so a certificate from a company's authority can be trusted too.
            using CertificateCollection refused = Utils.ParseCertificateChainBlob(certificate, _telemetry);
            _use.Presented(station, refused[0].Thumbprint);
            using ICertificateStore store = Rejected.OpenStore(_telemetry);
            await store.AddRejectedAsync(refused, _configuration.SecurityConfiguration.MaxRejectedCertificates, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.ParkFailed(_logger, ex, station);
        }
    }

    private async Task<bool> IsTrustedAsync(string thumbprint, CancellationToken ct)
    {
        using ICertificateStore store = _configuration.SecurityConfiguration.TrustedPeerCertificates.OpenStore(_telemetry);
        using CertificateCollection found = await store.FindByThumbprintAsync(thumbprint, ct);
        return found.Count > 0;
    }

    // The field may carry the whole chain; the PLC's own certificate comes
    // first.
    private string? LeafThumbprint(ByteString certificate)
    {
        if (certificate.IsEmpty)
        {
            return null;
        }

        using CertificateCollection chain = Utils.ParseCertificateChainBlob(certificate, _telemetry);
        return chain[0].Thumbprint;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Called while another failure is already on its way up; that one is what the station must hear about.")]
    private async Task CloseQuietlyAsync(ISession session)
    {
        try
        {
            using var bounded = new CancellationTokenSource(OpcUaPlcSession.CloseWait);
            await session.CloseAsync((int)OpcUaPlcSession.CloseWait.TotalMilliseconds, closeChannel: true, bounded.Token);
        }
        catch (Exception ex)
        {
            Log.CloseFailed(_logger, ServerText.Of(ex));
        }
        finally
        {
            session.Dispose();
        }
    }

    private async Task<EndpointDescription> FindEndpointAsync(Uri endpointUrl, string policyUri, CancellationToken ct)
    {
        using DiscoveryClient discovery = await DiscoveryClient.CreateAsync(
            endpointUrl,
            EndpointConfiguration.Create(_configuration),
            _telemetry,
            ct: ct);

        ArrayOf<EndpointDescription> endpoints = await discovery.GetEndpointsAsync(default, ct);

        EndpointDescription? match = endpoints.Find(endpoint => OpcUaPolicies.Usable(endpoint, policyUri));

        if (match is null)
        {
            throw new TransactionException(new TransactionError(
                ErrorCode.PlcConnectFailed,
                $"{endpointUrl} offers no SignAndEncrypt endpoint with policy {policyUri}."));
        }

        // A PLC announces its endpoints under its own address, which behind a
        // NAT router is not the one it is reached by. The station file's host
        // and port are the ones known to work, so they replace the announced
        // ones, as the SDK's own endpoint selection does.
        match.EndpointUrl = new UriBuilder(match.EndpointUrl!) { Host = endpointUrl.Host, Port = endpointUrl.Port }.Uri.ToString();
        return match;
    }

    // The link's connection as this protocol holds it. A station whose PLC
    // speaks another protocol never reaches this client.
    internal static OpcUaConnection Over(PlcLink plc) =>
        plc.Connection as OpcUaConnection
            ?? throw new ArgumentException($"Station '{plc.StationName}' reaches its PLC over {plc.Protocol.Title}, not OPC UA.", nameof(plc));

    private static partial class Log
    {
        [LoggerMessage(2000, LogLevel.Information, "Station {Station}: connected to {Endpoint} with {Policy}.")]
        public static partial void Connected(ILogger logger, string station, string endpoint, OpcUaSecurityPolicy policy);

        [LoggerMessage(2002, LogLevel.Warning, "Station {Station}: the PLC's refused certificate could not be put in the rejected store.")]
        public static partial void ParkFailed(ILogger logger, Exception exception, string station);

        [LoggerMessage(2001, LogLevel.Debug, "A session opened for a failed connection could not be closed: {Detail}")]
        public static partial void CloseFailed(ILogger logger, string detail);

        [LoggerMessage(2003, LogLevel.Warning, "The engine's own OPC UA private keys under '{PkiRoot}' were written under another data key and cannot be opened, so they were moved to '{SetAsideIn}' and a new certificate is made: every PLC has to trust it before DataRelay can connect.")]
        public static partial void OwnCertificateReplaced(ILogger logger, string pkiRoot, string setAsideIn);
    }
}
