using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.Tests.Pieces;

// The pieces compiled in, as one catalog.
public sealed class PieceCatalogTests
{
    // Two pieces of one kind and one name are refused when the catalog is
    // made, controllers, protocols, providers and probes alike; bridges are
    // told apart by their pair. Risk: a station validated, reached or run,
    // or a device recognised, by whichever came first, by the order of
    // registration.
    [Fact]
    public void TwoPiecesOfOneKindAndName_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new PieceCatalog([new TestController(), new TestController()], [], [], []));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [new TestProtocol("other"), new TestProtocol("other")], [], []));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [Provider("other"), Provider("other")]));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [], [new TestProbe("other"), new TestProbe("other")]));
    }

    // Two protocols, or two providers, whose names differ only by case are
    // refused when the catalog is made, since a name is the key of a section
    // and a file names a section whatever its case; two controllers so named
    // are two, since the file's "controller" is told apart by case. Risk: a
    // station reached or run by whichever piece came first, by the order of
    // registration.
    [Fact]
    public void TwoSectionPiecesOfOneKindWhoseNamesDifferOnlyByCase_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [new TestProtocol("link"), new TestProtocol("Link")], [], []));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [Provider("db"), Provider("DB")]));
        Assert.Equal(2, new PieceCatalog([], [new TestProtocol("link"), new TestProtocol("other")], [], []).Protocols.Count);
        Assert.Equal(2, new PieceCatalog([new TestController("Test"), new TestController("test")], [], [], []).Controllers.Count);
    }

    // A piece with no name, or only blanks, is refused when the catalog is
    // made, whatever its kind. Risk: a section or a controller no file can
    // name, and a path built from nothing.
    [Fact]
    public void APieceWithNoName_IsRefused()
    {
        foreach (string blank in new[] { "", " " })
        {
            Assert.Throws<ArgumentException>(() => new PieceCatalog([new TestController(blank)], [], [], []));
            Assert.Throws<ArgumentException>(() => new PieceCatalog([], [new TestProtocol(blank)], [], []));
            Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [Provider(blank)]));
        }
    }

    // A bridge naming a controller or a protocol the catalog does not hold
    // is refused when the catalog is made. Risk: a pair offered that no
    // station can name, or a piece left out of the catalog by mistake while
    // its bridge still names it.
    [Fact]
    public void ABridgeToAPieceNotListed_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new PieceCatalog([new TestController()], [new TestProtocol("other")], [new TestBridge("other", "Elsewhere")], []));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([new TestController()], [new TestProtocol("other")], [new TestBridge("elsewhere", "Test")], []));
        Assert.Single(new PieceCatalog([new TestController()], [new TestProtocol("other")], [new TestBridge("other", "Test")], []).Bridges);
    }

    // Two bridges of one protocol and one controller are refused when the
    // catalog is made. Risk: the stations of that pair carried by whichever
    // came first, by the order of registration.
    [Fact]
    public void TwoBridgesOfOnePair_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new PieceCatalog(
            [new TestController()],
            [new TestProtocol("other")],
            [new TestBridge("other", "Test"), new TestBridge("other", "Test")],
            []));
    }

    // A probe's bridge naming a controller or a probe the catalog does not
    // hold is refused when the catalog is made, and so are two bridges of
    // one probe and one controller. Risk: devices recognised for a
    // controller no station can be made for, a probe left out by mistake
    // while its bridge still names it, or a device read by whichever bridge
    // came first.
    [Fact]
    public void AProbesBridge_NamesRegisteredPiecesOnce()
    {
        PieceCatalog Catalog(params TestProbeBridge[] bridges) => new([new TestController()], [], [], [], [new TestProbe("look")], bridges);

        Assert.Throws<ArgumentException>(() => Catalog(new TestProbeBridge("look", "Elsewhere")));
        Assert.Throws<ArgumentException>(() => Catalog(new TestProbeBridge("elsewhere", "Test")));
        Assert.Throws<ArgumentException>(() => Catalog(new TestProbeBridge("look", "Test"), new TestProbeBridge("look", "Test")));
        Assert.Single(Catalog(new TestProbeBridge("look", "Test")).ProbeBridges);
    }

    // A probe is started with the bridges that name it and no other. Tried
    // with two probes and one bridge. Risk: a probe reading devices through
    // another probe's bridge, which reads another wire format.
    [Fact]
    public void AProbe_IsStartedWithItsBridgesAlone()
    {
        var one = new TestProbe("one");
        var two = new TestProbe("two");
        var bridge = new TestProbeBridge("one", "Test");
        var catalog = new PieceCatalog([new TestController()], [], [], [], [one, two], [bridge]);

        Assert.Equal([bridge], catalog.BridgesOf(one));
        Assert.Empty(catalog.BridgesOf(two));
    }

    // A protocol connects to a controller only through a bridge between
    // them, whatever bridges other pairs have, and is handed at its start
    // the bridges that name it and no other. Tried with two protocols and
    // two controllers, one bridge between protocol one and controller Test,
    // the other between protocol two and controller Other. Risk: a station
    // paired with a protocol that cannot carry its tags, a pair refused
    // because another pair's bridge exists, or a protocol at work with
    // another protocol's bridge.
    [Fact]
    public void AProtocol_ConnectsThroughItsBridgesAlone()
    {
        var one = new TestProtocol("one");
        var two = new TestProtocol("two");
        var test = new TestController();
        var other = new TestController("Other");
        var bridge = new TestBridge("one", "Test");
        var otherBridge = new TestBridge("two", "Other");
        var catalog = new PieceCatalog([test, other], [one, two], [bridge, otherBridge], []);

        Assert.True(catalog.Connects(one, test));
        Assert.False(catalog.Connects(two, test));
        Assert.False(catalog.Connects(one, other));
        Assert.Equal([bridge], catalog.BridgesOf(one));
        Assert.Equal([otherBridge], catalog.BridgesOf(two));
    }

    // A protocol watching no tag (zero or less) is refused when the catalog
    // is made; one is enough. Risk: a protocol no station could run on.
    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void AProtocolWatchingNoTag_IsRefused(int mostWatchedTags, bool accepted)
    {
        PieceCatalog Make() => new([], [new TestProtocol("other", mostWatchedTags: mostWatchedTags)], [], []);

        if (accepted)
        {
            Assert.Single(Make().Protocols);
        }
        else
        {
            Assert.Throws<ArgumentException>(Make);
        }
    }

    // A protocol's Overclock intervals are each positive and listed once,
    // and may be none at all, for a protocol that offers no Overclock.
    // Risk: an interval of no time, which would read the PLC without pause,
    // or two choices a person cannot tell apart. Tried with none, two and
    // the shortest, 1 ms, accepted, then 0, a negative one and one listed
    // twice refused.
    [Theory]
    [InlineData(new int[0], true)]
    [InlineData(new[] { 10, 20 }, true)]
    [InlineData(new[] { 1 }, true)]
    [InlineData(new[] { 0, 10 }, false)]
    [InlineData(new[] { -5 }, false)]
    [InlineData(new[] { 10, 10 }, false)]
    public void AProtocolsOverclockIntervals_ArePositiveAndOnce(int[] intervals, bool accepted)
    {
        PieceCatalog Make() => new([], [new TestProtocol("other", overclockIntervals: intervals)], [], []);

        if (accepted)
        {
            Assert.Single(Make().Protocols);
        }
        else
        {
            Assert.Throws<ArgumentException>(Make);
        }
    }

    // The catalog's warnings are every bridge's, so each is held to the
    // page's texts. Tried with two bridges, one warning each. Risk: a
    // session's warning shown as its bare code, its text never checked.
    [Fact]
    public void TheCatalogsWarnings_AreEveryBridges()
    {
        var catalog = new PieceCatalog(
            [new TestController(), new TestController("Other")],
            [new TestProtocol("other")],
            [new TestBridge("other", "Test") { Warnings = ["warning.one"] }, new TestBridge("other", "Other") { Warnings = ["warning.two"] }],
            []);

        Assert.Equal(["warning.one", "warning.two"], catalog.Warnings.Order(StringComparer.Ordinal));
    }

    // A protocol whose messages carry no element of an array (zero or less)
    // is refused when the catalog is made; one element is enough.
    // Risk: no array tag any station could name, and a highest Start that
    // overflows an int.
    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void AProtocolCarryingNoArrayElement_IsRefused(int mostArrayElements, bool accepted)
    {
        PieceCatalog Make() => new([], [new TestProtocol("other", mostArrayElements: mostArrayElements)], [], []);

        if (accepted)
        {
            Assert.Single(Make().Protocols);
        }
        else
        {
            Assert.Throws<ArgumentException>(Make);
        }
    }

    // A provider named as the credential beside the sections of the
    // "database" part, in any case, is refused when the catalog is made.
    // Risk: a provider whose section is always read as the credential, so no
    // station can ever reach it.
    [Fact]
    public void AProviderNamedAsTheCredential_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [new TestDatabaseProvider("credential")]));
        Assert.Throws<ArgumentException>(() => new PieceCatalog([], [], [], [new TestDatabaseProvider("CREDENTIAL")]));
        Assert.Single(new PieceCatalog([], [], [], [new TestDatabaseProvider("credentials")]).Providers);
    }

    // A controller is found by its name exactly, as the file's "controller"
    // is told apart by case; a provider by its name whatever its case, as a
    // section is, since no two differ by case alone; a name no piece has, or
    // none, finds nothing. Tried with each kind's registered name, another
    // case of it, another name and null. A station or a credential matched
    // to a piece from another name would reach a PLC or a database nobody
    // chose; a provider typed in another case would be refused for nothing.
    [Fact]
    public void APiece_IsFoundByItsName()
    {
        var catalog = new PieceCatalog([new TestController()], [new TestProtocol("test")], [], [Provider("test")]);

        Assert.Equal(("Test", "test", "test"), (catalog.Controller("Test")?.Name, catalog.Provider("test")?.Name, catalog.Provider("TEST")?.Name));
        Assert.Null(catalog.Controller("TEST"));
        foreach (string? name in new[] { "Other", null })
        {
            Assert.Null(catalog.Controller(name));
            Assert.Null(catalog.Provider(name));
        }
    }

    // Every piece is listed once among the pieces, whatever its kind, so
    // whoever gathers what all of them share, as their codes, misses none.
    [Fact]
    public void Pieces_ListsEveryPieceOfEveryKind()
    {
        var probe = new TestProbe();
        var catalog = new PieceCatalog([TestController.Instance], [TestCatalog.Protocol], [], [TestCatalog.Provider], [probe]);

        Assert.Equal([TestController.Instance, TestCatalog.Protocol, TestCatalog.Provider, probe], catalog.Pieces);
    }

    private static TestDatabaseProvider Provider(string name) => new(name);
}
