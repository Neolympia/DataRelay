using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// OPC UA prepared at the engine's start and put to work by a host.
public sealed class OpcUaStartTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayOpcUaStart", Guid.NewGuid().ToString("N"));

    public OpcUaStartTests() => Directory.CreateDirectory(_root);

    private string Secrets => Path.Combine(_root, "secrets");

    private string Protocols => Path.Combine(_root, "protocols");

    // A host that ran the engine lets go of OPC UA's client when it is
    // disposed: the engine's own certificates, with their private keys, are
    // no longer held, and nothing is left at work on the trust stores. Risk:
    // keys kept in memory after the engine ended, or a task of the stack
    // that puts back a store folder taken away. Tried with a host started
    // with no stations and stopped, whose protocols' folder is then deleted.
    [Fact]
    public async Task DisposingTheHost_LetsGoOfTheKeysAndTheTrustStores()
    {
        EngineStartup startup = await PrepareAsync(Seal());
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddEngine(startup);
        IOwnCertificates own;
        using (IHost host = builder.Build())
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
            own = Assert.Single(host.Services.GetServices<IRunningProtocol>()).OwnCertificates!;
            Assert.NotEmpty(own.List());
            await host.StopAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(own.List());
        Directory.Delete(Protocols, recursive: true);
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(Protocols));
    }

    // OPC UA keeps its files in a folder of its own under the protocols'
    // root, named as its section is, and nothing beside it: tried with a
    // start with no stations, which makes the engine's own certificate.
    // Risk: a second protocol writing among OPC UA's trust stores, or a
    // snapshot taking a protocol's file as another's.
    [Fact]
    public async Task OpcUa_KeepsItsFilesInAFolderOfItsOwn()
    {
        EngineStartup startup = await PrepareAsync(Seal());
        Assert.Single(startup.Protocols).Dispose();

        Assert.Equal([Path.Combine(Protocols, "opcUa")], Directory.GetFileSystemEntries(Protocols));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(Protocols, "opcUa", "certs")));
    }

    // A data key that will not open stops the start: the engine's own OPC UA
    // keys open only under a password drawn from it, so no station could
    // connect. Tried with a key file damaged after it was made, and a
    // station file beside it. Risk: a start that runs every station on keys
    // it cannot open, each failing on its own.
    [Fact]
    public async Task AKeyThatWillNotOpen_StopsTheStart()
    {
        DataSeal made = Seal();
        SealedStations.Write(_root, Secrets, "line1", "{}");
        await File.WriteAllBytesAsync(made.KeyFile!, [1, 2, 3, 4, 5, 6, 7], TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<DataKeyUnavailableException>(() => PrepareAsync(Seal()));
    }

    // A host with the engine offers the search of devices, with the catalog's
    // probes started on their bridges, and none has begun. Risk: a search
    // whose registration fails only when a person first asks for one.
    [Fact]
    public async Task AHost_OffersTheSearch()
    {
        EngineStartup startup = await PrepareAsync(Seal());
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddEngine(startup);
        using IHost host = builder.Build();

        Assert.Null(await host.Services.GetRequiredService<DeviceSearch>().ReadAsync([]));
    }

    // OPC UA's client is put to work once: a second protocol at work on it
    // is refused. Risk: two protocols each disposing the one client, the
    // first ending the other's sessions and trust stores.
    [Fact]
    public async Task TheClient_IsPutToWorkOnce()
    {
        EngineStartup startup = await PrepareAsync(Seal());
        IPreparedProtocol prepared = Assert.Single(startup.Protocols);

        using var running = (IDisposable)prepared.Run(NullLoggerFactory.Instance);

        Assert.Throws<InvalidOperationException>(() => prepared.Run(NullLoggerFactory.Instance));
    }

    private DataSeal Seal() => EnginePreparation.SealOf(_root, Secrets, new PlainKeyKeeper());

    private Task<EngineStartup> PrepareAsync(DataSeal seal) =>
        EnginePreparation.PrepareAsync(_root, NullLoggerFactory.Instance, Protocols, Secrets, seal, EngineSetup.Catalog, TestContext.Current.CancellationToken);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
