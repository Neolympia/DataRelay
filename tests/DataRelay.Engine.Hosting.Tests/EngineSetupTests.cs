using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Secrets;
using DataRelay.Probes.Profinet.Siemens;
using DataRelay.Probes.Snmp.Siemens;
using DataRelay.Protocols.OpcUa.Siemens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

public sealed class EngineSetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayEngineSetup", Guid.NewGuid().ToString("N"));

    public EngineSetupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // The Siemens dialect is OPC UA's bridge to the Siemens controller, and
    // the catalog compiled in connects the two through it alone. Risk: a
    // Siemens station refused over OPC UA, or a controller let over OPC UA
    // with no dialect, passing validation and then failing every connection
    // and every browse of its stations.
    [Fact]
    public void TheSiemensDialect_BridgesOpcUaToSiemens()
    {
        IPlcProtocol opcUa = Assert.Single(EngineSetup.Catalog.Protocols);

        Assert.Equal((opcUa.Name, SiemensController.Instance.Name), (SiemensDialect.Instance.Protocol, SiemensDialect.Instance.Controller));
        Assert.Equal([SiemensDialect.Instance], EngineSetup.Catalog.BridgesOf(opcUa));
        Assert.True(EngineSetup.Catalog.Connects(opcUa, SiemensController.Instance));
    }

    // The catalog compiled in finds devices with SNMP and PROFINET, and each
    // probe tells Siemens CPUs apart through its Siemens bridge. Risk: a
    // search that reads every agent and recognises none, or a probe handed
    // a bridge it cannot read through.
    [Fact]
    public void EachProbe_IsBridgedToSiemens()
    {
        IProbeBridge[] bridges = [SiemensSnmp.Instance, SiemensProfinet.Instance];

        Assert.Equal(bridges.Select(bridge => bridge.Probe), EngineSetup.Catalog.Probes.Select(probe => probe.Name));
        Assert.Equal(bridges.Select(bridge => new[] { bridge }), EngineSetup.Catalog.Probes.Select(EngineSetup.Catalog.BridgesOf));
        Assert.All(bridges, bridge => Assert.Equal(SiemensController.Instance.Name, bridge.Controller));
    }

    // A host's logs let through a protocol's library only from the floor the
    // protocol sets for its category, and every other category at the host's own level:
    // tried with a test protocol that sets Warning on "Library". Risk: a
    // library narrating every step into the plant's logs, or a floor that
    // silences the engine's own lines too.
    [Fact]
    public void AProtocolsLogFloors_QuietOnlyItsLibrary()
    {
        var protocol = new TestProtocol("test", logFloors: new Dictionary<string, LogLevel> { ["Library"] = LogLevel.Warning });
        var catalog = new PieceCatalog([TestController.Instance], [protocol], [new TestBridge(protocol.Name, TestController.Instance.Name)], [TestCatalog.Provider]);

        using ILoggerFactory factory = LoggerFactory.Create(logging => logging.AddProvider(new EveryLevel()).SetMinimumLevel(LogLevel.Trace).QuietPieces(catalog));

        Assert.False(factory.CreateLogger("Library.Transport").IsEnabled(LogLevel.Information));
        Assert.True(factory.CreateLogger("Library.Transport").IsEnabled(LogLevel.Warning));
        Assert.True(factory.CreateLogger("DataRelay.Engine").IsEnabled(LogLevel.Information));
    }

    // A host with the engine resolves what its startup holds as that very
    // object, the aliases, the credentials (as themselves and as the
    // resolver of secrets) and what the protocols hold: the PLCs'
    // certificates as one list, and the engine's own certificates, each with
    // its protocol. Tried with a test protocol that keeps one of each. Risk:
    // a second set of aliases or credentials made by the container, so the
    // logs hide nothing the studio knows and a credential saved is never seen
    // by the engine; or a list of certificates that misses what a protocol
    // keeps.
    [Fact]
    public async Task AddEngine_ResolvesTheStartupsOwnInstancesAndTheCertificatesOfItsProtocols()
    {
        var now = DateTimeOffset.UnixEpoch;
        var plc = new PlcCertificate("AA", "bb", "CN=plc", "CN=ca", null, now, now, CertificateStanding.Trusted, false, []);
        var own = new OwnCertificate("CC", "dd", "CN=own", "RSA", now, now);
        TestProtocol? protocol = null;
        PieceCatalog catalog = TestCatalog.With(running: each => new TestRunningProtocol(protocol = (TestProtocol)each, new UnreachablePlc(), new KeptCertificates(plc), new KeptOwnCertificates(own)));
        EngineStartup startup = await PrepareAsync(catalog);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEngine(startup);
        await using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(startup.Aliases, provider.GetRequiredService<LogAliases>());
        Assert.Same(startup.Secrets, provider.GetRequiredService<SealedSecrets>());
        Assert.Same(startup.Secrets, provider.GetRequiredService<ISecretResolver>());
        Assert.Equal([plc], await provider.GetRequiredService<IPlcCertificates>().ListAsync(TestContext.Current.CancellationToken));
        ProtocolOwnCertificate kept = Assert.Single(provider.GetRequiredService<ProtocolOwnCertificates>().List());
        Assert.Equal((protocol, own), (kept.Protocol, kept.Certificate));
    }

    // A host waits for the engine at shutdown for the ceiling the setup
    // names, and that ceiling is longer than the engine's own wait for runs in
    // flight. Risk: the host's 30 second default cutting a slow stored
    // procedure off, or the host cutting the engine off before it has logged
    // what it left unfinished.
    [Fact]
    public async Task AddEngine_LetsTheHostWaitLongerThanTheEngineDoes()
    {
        EngineStartup startup = await PrepareAsync(TestCatalog.Instance);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEngine(startup);
        await using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(EngineSetup.ShutdownCeiling, provider.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);
        Assert.True(EngineSetup.ShutdownCeiling > EngineService.DefaultStopDeadline);
    }

    private Task<EngineStartup> PrepareAsync(PieceCatalog catalog) =>
        EnginePreparation.PrepareAsync(
            _root,
            NullLoggerFactory.Instance,
            Path.Combine(_root, "protocols"),
            Path.Combine(_root, "secrets"),
            EnginePreparation.SealOf(_root, Path.Combine(_root, "secrets"), new PlainKeyKeeper()),
            catalog,
            TestContext.Current.CancellationToken);
}
