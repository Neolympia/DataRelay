using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// What the process runs and what it leaves out. A station that would fail at
// its first transaction must never reach the point of connecting, and
// whoever looks has to be told why in plain words; but one bad station must
// not keep the rest of the plant from running. On the test pieces.
public sealed class EnginePreparationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayEnginePreparation", Guid.NewGuid().ToString("N"));

    private string KeyFolder => Path.Combine(_root, "secrets");

    public EnginePreparationTests() => Directory.CreateDirectory(_root);

    // A configuration folder that does not exist is a problem naming that
    // folder, with no station and no exception, so a mistyped path is told to
    // the operator instead of crashing the start or passing as an empty plant.
    [Fact]
    public async Task Prepare_PathDoesNotExist_IsAProblemNamingTheFolder()
    {
        EngineStartup startup = await PrepareAsync(Path.Combine(_root, "nowhere"));

        Assert.Empty(startup.Stations);
        StationLoadError problem = Assert.Single(startup.Problems);
        Assert.EndsWith("nowhere", problem.File, StringComparison.Ordinal);
        Assert.Equal(StationCodes.FileUnreadable, problem.Error.Code);
    }

    // A plant with nothing configured yet: the engine starts and waits for its
    // first station. Risk: an empty configuration folder taken as a fault, so a
    // new installation cannot start.
    [Fact]
    public async Task Prepare_EmptyDirectory_StartsWithNothing()
    {
        EngineStartup startup = await PrepareAsync(_root);

        Assert.Empty(startup.Stations);
        Assert.Empty(startup.Problems);
    }

    // A station file that fails validation is left out of what runs and comes
    // back as problems. An invalid station never reaches the point of
    // connecting to a PLC.
    [Fact]
    public async Task Prepare_InvalidStation_ListsWhatIsWrong()
    {
        SealedStations.Write(_root, KeyFolder, "broken", """{ "name": "", "transactions": [] }""");

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Empty(startup.Stations);
        Assert.NotEmpty(startup.Problems);
    }

    // The failure an integrator meets most often: the file is fine but nobody
    // set the credential. The message has to say how to set it, with its name,
    // or the next half hour goes into guessing it.
    [Fact]
    public async Task Prepare_SecretMissing_LeavesTheStationOutAndSaysHowToSetIt()
    {
        string file = WriteStation("Missing", "NotSetAnywhere");

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Empty(startup.Stations);
        StationLoadError problem = Assert.Single(startup.Problems);
        Assert.Equal(file, problem.File);
        Assert.Contains("DataRelay credentials set NotSetAnywhere", problem.Error.Message, StringComparison.Ordinal);
    }

    // One station that cannot start, here for a missing credential, is
    // reported and left out while every other station still runs: a fault in
    // one line's configuration must not stop the plant.
    [Fact]
    public async Task Prepare_OneBadStation_TheOthersStillRun()
    {
        const string credential = "EngineSetupPartialDb";
        WriteStation("Ready", credential);
        WriteStation("Missing", "NotSetAnywhere");
        Keep(credential);

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Equal("Ready", Assert.Single(startup.Stations).Name);
        Assert.Single(startup.Problems);
    }

    // When the file is valid and its credential is set, the station is handed
    // back to run with no problem, together with the configuration path, the
    // catalog it was read with and every protocol of it prepared. Risk: a valid
    // station handed back with a problem, or without its protocols prepared, so
    // nothing runs.
    [Fact]
    public async Task Prepare_EverythingInPlace_HandsBackTheStationsAndTheProtocolsPrepared()
    {
        const string credential = "EngineSetupTestDb";
        WriteStation("Ready", credential);
        Keep(credential);

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Empty(startup.Problems);
        Assert.Equal("Ready", Assert.Single(startup.Stations).Name);
        Assert.Equal(_root, startup.ConfigurationPath);
        Assert.Same(TestCatalog.Instance, startup.Catalog);
        Assert.IsType<TestPreparedProtocol>(Assert.Single(startup.Protocols));
    }

    // A protocol that cannot prepare stops the start, and every protocol
    // prepared before it is disposed. Risk: a start that half fails leaving
    // open what the protocols prepared.
    [Fact]
    public async Task Prepare_AProtocolThatCannotPrepare_StopsTheStart_AndDisposesThoseBefore()
    {
        TestPreparedProtocol? prepared = null;
        var catalog = new PieceCatalog(
            [TestController.Instance],
            [
                new TestProtocol("one", protocol => prepared = new TestPreparedProtocol(new TestRunningProtocol(protocol, new UnreachablePlc()))),
                new TestProtocol("two")
            ],
            [],
            []);

        await Assert.ThrowsAsync<NotSupportedException>(() => PrepareAsync(_root, catalog));

        Assert.True(prepared?.Disposed);
    }

    // At start each protocol of the catalog is handed the bridges that name
    // it, and no other. Tried with two protocols and a bridge to one. Risk:
    // a protocol at work without the dialect of a controller it was paired
    // with, or with another protocol's.
    [Fact]
    public async Task Prepare_HandsEachProtocolItsOwnBridges()
    {
        var one = new TestProtocol("one", protocol => new TestPreparedProtocol(new TestRunningProtocol(protocol, new UnreachablePlc())));
        var two = new TestProtocol("two", protocol => new TestPreparedProtocol(new TestRunningProtocol(protocol, new UnreachablePlc())));
        var bridge = new TestBridge("one", TestController.Instance.Name);

        await PrepareAsync(_root, new PieceCatalog([TestController.Instance], [one, two], [bridge], []));

        Assert.Equal([bridge], one.Started?.Bridges);
        Assert.Equal([], two.Started?.Bridges);
    }

    // The aliases a startup is given hide the names of its stations in a
    // text, before any log can quote them. Tried with one station and a text
    // that names it. Risk: a station's name written in the process logs in
    // the clear until a credential happens to be saved.
    [Fact]
    public async Task WithAliases_HidesTheNamesOfTheStationsInAText()
    {
        WriteStation("PressLine7", "AliasDb");
        Keep("AliasDb");
        EngineStartup startup = await PrepareAsync(_root);
        var aliases = new LogAliases();
        aliases.Begin(startup.Seal, LogAliases.SealedIn(Path.Combine(_root, "aliases"), startup.Seal));

        EngineStartup withAliases = startup.WithAliases(aliases);

        Assert.Same(aliases, withAliases.Aliases);
        string hidden = withAliases.Aliases.Hide("station PressLine7 stopped");
        Assert.DoesNotContain("PressLine7", hidden, StringComparison.Ordinal);
        Assert.Contains(aliases.AliasOf("PressLine7"), hidden, StringComparison.Ordinal);
    }

    // The names of a station saved and never applied are hidden too, though
    // it does not run: its PLC and its database are reached to browse them.
    // Risk: a draft brought by a snapshot to another computer named in the
    // clear by the first error of its PLC.
    [Fact]
    public async Task WithAliases_HidesTheNamesOfAStationOnlySaved()
    {
        DataSeal seal = SealedStations.SealFor(KeyFolder, _root);
        StationFile.SealedIn(_root, seal).Write("draft", Encoding.UTF8.GetBytes(TestStation.Json("PressLine8", "AliasDb")));
        EngineStartup startup = await PrepareAsync(_root);
        var aliases = new LogAliases();
        aliases.Begin(startup.Seal, LogAliases.SealedIn(Path.Combine(_root, "aliases"), startup.Seal));

        string hidden = startup.WithAliases(aliases).Aliases.Hide("station PressLine8 stopped");

        Assert.Empty(startup.Stations);
        Assert.Equal($"station {aliases.AliasOf("PressLine8")} stopped", hidden);
    }

    // When reading the stations fails, the start stops with that fault and
    // every protocol already prepared is disposed. Tried with a data key
    // that the system's keeper cannot give back and a station file kept
    // under it. Risk: a start that fails after the protocols opened what
    // they keep (trust stores, watches) and leaves it open.
    [Fact]
    public async Task Prepare_WhenReadingTheStationsFails_DisposesTheProtocolsAndStops()
    {
        WriteStation("Line", "Db");
        TestPreparedProtocol? prepared = null;
        var catalog = new PieceCatalog(
            [TestController.Instance],
            [new TestProtocol("one", protocol => prepared = new TestPreparedProtocol(new TestRunningProtocol(protocol, new UnreachablePlc())))],
            [],
            []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => EnginePreparation.PrepareAsync(_root, NullLoggerFactory.Instance, Path.Combine(_root, "protocols"), KeyFolder, EnginePreparation.SealOf(_root, KeyFolder, new BrokenKeeper()), catalog, TestContext.Current.CancellationToken));

        Assert.True(prepared?.Disposed);
    }

    private void Keep(string credential) =>
        new SealedSecrets(KeyFolder, SealedStations.SealFor(KeyFolder, _root)).Save(credential, TestCredential.Of("server;db;login;password"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // At start a station whose credential was set for another provider than
    // its database's stays out, with that reason at the field naming the
    // credential. A connection string of one kind of database handed to
    // another's driver would fail at every run, or reach a server nobody meant.
    [Fact]
    public async Task ACredentialOfAnotherProvider_KeepsItsStationOut()
    {
        new SealedSecrets(KeyFolder, SealedStations.SealFor(KeyFolder, _root)).Save("OtherKind", new Credential("Other", new Secret("Server=nowhere")));
        WriteStation("other", "OtherKind");

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Empty(startup.Stations);
        ConfigurationError error = Assert.Single(startup.Problems).Error;
        Assert.Equal((SecretCodes.SecretOtherProvider, DatabaseLink.CredentialPath), (error.Code, error.Path));
    }

    // At start a station runs on a credential kept encrypted, and one whose
    // kept file will not open stays out with that reason, while the other runs.
    // One unreadable file stopping every station would halt the plant for one
    // line's credential.
    [Fact]
    public async Task AKeptCredential_LetsItsStationRun_AndAnUnreadableOneKeepsItOut()
    {
        SealedSecrets secrets = new(KeyFolder, SealedStations.SealFor(KeyFolder, _root));
        secrets.Save("KeptGood", TestCredential.Of("server;db;login;password"));
        secrets.Save("KeptBroken", TestCredential.Of("server;db;login;password"));
        File.WriteAllBytes(Path.Combine(KeyFolder, SealedSecrets.FilePrefix + "KEPTBROKEN.sealed"), [1, 2, 3]);
        WriteStation("good", "KeptGood");
        WriteStation("broken", "KeptBroken");

        EngineStartup startup = await PrepareAsync(_root);

        Assert.Equal("good", Assert.Single(startup.Stations).Name);
        Assert.Equal(SecretCodes.SecretUnreadable, Assert.Single(startup.Problems).Error.Code);
    }

    private Task<EngineStartup> PrepareAsync(string path, PieceCatalog? catalog = null) =>
        EnginePreparation.PrepareAsync(
            path,
            NullLoggerFactory.Instance,
            Path.Combine(_root, "protocols"),
            KeyFolder,
            EnginePreparation.SealOf(path, KeyFolder, new PlainKeyKeeper()),
            catalog ?? TestCatalog.Instance,
            TestContext.Current.CancellationToken);

    private string WriteStation(string name, string credential) =>
        SealedStations.Write(_root, KeyFolder, name, TestStation.Json(name, credential));

    private sealed class BrokenKeeper : IDataKeyKeeper
    {
        public byte[] Protect(byte[] key) => throw new InvalidOperationException("broken");

        public byte[] Unprotect(byte[] protectedKey) => throw new InvalidOperationException("broken");
    }
}
