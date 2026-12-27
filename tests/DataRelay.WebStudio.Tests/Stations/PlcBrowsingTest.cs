using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The editor's way to the PLCs: which PLC a station names, which entries the
// panel lists, what is refused before the PLC is asked, and how long each
// question waits. The PLC behind it is a stand-in; the real browser is tried
// against the bench in the engine's smoke tests, and the endpoints against a
// PLC that does not answer in PlcBrowsingApiTest.
public sealed class PlcBrowsingTest : IDisposable
{
    private static readonly PlcChildren Blocks = new([new PlcNode("Types", "\"Types\"", PlcNodeKind.Container, "Types")], Truncated: false);

    private const string Text = "\"Types\".\"AString\"";

    private static readonly AuditActor By = new("Integrator", AuditActor.Session, "127.0.0.1");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-browse-").FullName;
    private readonly StationFolder _folder;
    private readonly AuditLog _audit;
    private readonly LogAliases _aliases = new();
    private readonly ManualClock _clock = new();

    public PlcBrowsingTest()
    {
        _folder = TestStationFolder.In(_directory);
        _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _audit.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    // Every saved station is an entry of its own, in the order of its file
    // name, and only one whose file says how to reach its PLC is checked:
    // tried with a reachable PLC, an unreachable one, a second station on
    // the same host, and three that name no usable PLC (no host, no
    // controller, a file that is not JSON). Dropping the unusable ones
    // would hide a station from whoever looks for it; checking them would
    // reach an address the file does not really give.
    [Fact]
    public async Task EverySavedStation_IsAnEntry_AndOnlyAUsableLinkIsChecked()
    {
        await SaveAsync("a-up", TestStation.Config("Up").ReachedAt("up"));
        await SaveAsync("b-down", TestStation.Config("Down").ReachedAt("down"));
        await SaveAsync("c-twin", TestStation.Config("Twin").ReachedAt("up"));
        await SaveAsync("d-blank", TestStation.Config("Blank").ReachedAt(""));
        await SaveAsync("e-open", TestStation.Config("Open") with { Controller = null });
        await _folder.WriteAsync("f-broken", "{ not json", Ct);
        var browser = new StandInBrowser(plc => plc.Connection.Names.Contains("up"));

        IReadOnlyList<PlcEntry> entries = await Browsing(browser).ListAsync(Ct);

        Assert.Equal(
            [
                new PlcEntry("a-up", "Up", "up", PlcState.Reachable),
                new PlcEntry("b-down", "Down", "down", PlcState.Unreachable),
                new PlcEntry("c-twin", "Twin", "up", PlcState.Reachable),
                new PlcEntry("d-blank", "Blank", "", PlcState.NoLink),
                new PlcEntry("e-open", "Open", TestStation.Host, PlcState.NoLink),
                new PlcEntry("f-broken", null, null, PlcState.NoLink)
            ],
            entries);
        Assert.Equal(3, browser.ReachChecks);
    }

    // A PLC's check is shared for a few seconds among everybody asking for
    // the list, and made anew after them, or at once when the station has
    // been saved again. Tried with ten lists together, one more, one after
    // the station changed its PLC and one after the time, the computer's clock
    // set back an hour meanwhile. Risk: many pages, or a client that asks
    // without pause, opening connections to every PLC of the plant until one
    // has none left for the line; or a PLC shown as it was for an hour.
    [Fact]
    public async Task ACheck_IsSharedForAWhile_AmongWhoeverAsks()
    {
        await SaveAsync("line1", TestStation.Config("Line1").ReachedAt("up"));
        var browser = new StandInBrowser(plc => plc.Connection.Names.Contains("up"));
        PlcBrowsing browsing = Browsing(browser);

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => browsing.ListAsync(Ct)));
        await browsing.ListAsync(Ct);
        Assert.Equal(1, browser.ReachChecks);

        await SaveAsync("line1", TestStation.Config("Line1").ReachedAt("down"));
        Assert.Equal(PlcState.Unreachable, Assert.Single(await browsing.ListAsync(Ct)).State);
        Assert.Equal(2, browser.ReachChecks);

        _clock.Set(TimeSpan.FromHours(-1));
        _clock.Advance(PlcBrowsing.SharedFor);
        await browsing.ListAsync(Ct);
        Assert.Equal(3, browser.ReachChecks);
    }

    // The PLC of a station only saved is hidden in the logs as one that runs
    // is, from before it is asked. Risk: the protocol's library writing the
    // PLC's name in the process logs in the clear.
    [Fact]
    public async Task ASavedStationsPlc_IsKnownToTheAliases_BeforeItIsAsked()
    {
        DataSeal seal = TestSeal.In(_directory);
        _aliases.Begin(seal, LogAliases.SealedIn(_directory, seal));
        await SaveAsync("line1", TestStation.Config("Line1").ReachedAt("press7"));
        string? whenAsked = null;

        await Browsing(new StandInBrowser(_ =>
        {
            whenAsked = _aliases.Hide("No route to press7.");
            return true;
        })).ListAsync(Ct);

        Assert.Equal($"No route to {_aliases.AliasOf("press7")}.", whenAsked);
    }

    // An endpoint that does not take the connection within the wait is
    // unreachable, and every PLC is checked at once: three that never answer,
    // with a wait of two seconds, are all waiting together and the list is
    // over within five, where one after the other would take six. One after
    // the other, a panel with many stations would take their waits summed.
    // Each check starts after its station's file is read, and a loaded
    // machine can space those reads by more than a short wait, ending the
    // first check before the last begins: the wait is long against them.
    [Fact]
    public async Task PlcsThatDoNotAnswer_AreUnreachable_CheckedAtOnce()
    {
        await SaveAsync("line1", TestStation.Config("Linea1"));
        await SaveAsync("line2", TestStation.Config("Linea2"));
        await SaveAsync("line3", TestStation.Config("Linea3"));
        var browser = new StandInBrowser(_ => null, wait: TimeSpan.FromSeconds(2));

        Task<IReadOnlyList<PlcEntry>> listing = Browsing(browser).ListAsync(Ct);

        Assert.Same(listing, await Task.WhenAny(listing, Task.Delay(TimeSpan.FromSeconds(5), Ct)));
        Assert.All(await listing, entry => Assert.Equal(PlcState.Unreachable, entry.State));
        Assert.Equal(3, browser.MostAtOnce);
    }

    // Browsing a PLC and finding a text's length are each a capability the
    // protocol may lack, apart from the other: a station whose protocol
    // cannot browse is listed as not browsable, apart from a file with no
    // link, and its tree is refused so, while its texts' lengths are still
    // found; one whose protocol cannot probe is refused a length, before the
    // log, while its tree is still read. Tried with a protocol that offers
    // only the probe and one that offers only the browser. Risk: a protocol
    // asked for what it does not offer, a file that is right told to be
    // mended, or a missing probe taking the browse down with it.
    [Fact]
    public async Task EachCapabilityAProtocolLacks_IsRefusedAlone()
    {
        await SaveAsync("line1", TestStation.Config("Linea1").ReachedAt("plc"));
        var probe = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));
        var browser = new StandInBrowser(_ => true, Blocks);
        var onlyProbe = new PlcBrowsing(_folder, Protocols(browser: null, probe), TestCatalog.Instance, _audit, _aliases, _clock);
        var onlyBrowser = new PlcBrowsing(_folder, Protocols(browser, probe: null), TestCatalog.Instance, _audit, _aliases, _clock);

        Assert.Equal([new PlcEntry("line1", "Linea1", "plc", PlcState.NotBrowsable)], await onlyProbe.ListAsync(Ct));
        Assert.Equal(BrowseStatus.NotBrowsable, (await onlyProbe.ChildrenAsync("line1", null, Ct)).Status);
        Assert.Equal(BrowseStatus.Found, (await onlyProbe.StringLengthAsync("line1", Text, By, Ct)).Status);
        int logged = (await EntriesAsync()).Length;
        Assert.Equal(BrowseStatus.LengthNotOffered, (await onlyBrowser.StringLengthAsync("line1", Text, By, Ct)).Status);
        Assert.Equal(logged, (await EntriesAsync()).Length);
        Assert.Equal(BrowseStatus.Found, (await onlyBrowser.ChildrenAsync("line1", null, Ct)).Status);
        Assert.Empty(browser.Measured);
        Assert.Empty(probe.Browsed);
    }

    // Only a station with a saved file has a PLC to browse: an id with no
    // file, and one that cannot be a file name, are no station, and the PLC
    // is not asked. Browsing anything else would reach a PLC no file names.
    [Theory]
    [InlineData("nowhere")]
    [InlineData("../line1")]
    public async Task AStationWithoutASavedFile_IsNoStation(string id)
    {
        await SaveAsync("line1", TestStation.Config());
        var browser = new StandInBrowser(_ => true, Blocks);

        BrowseAnswer answer = await Browsing(browser).ChildrenAsync(id, null, Ct);

        Assert.Equal(BrowseStatus.NoStation, answer.Status);
        Assert.Empty(browser.Browsed);
    }

    // A saved file that does not say how to reach the PLC, or as which kind of
    // controller to read it, is refused before any PLC is asked, tried with
    // no host, a section that does not read, no protocol, no controller and
    // a file that is not JSON.
    [Theory]
    [InlineData("""{ "Name": "Linea1", "Controller": "Test", "Plc": { "Test": { "Host": "" } } }""")]
    [InlineData("""{ "Name": "Linea1", "Controller": "Test", "Plc": { "Test": { "Host": "plc", "Port": 1 } } }""")]
    [InlineData("""{ "Name": "Linea1", "Controller": "Test", "Plc": {} }""")]
    [InlineData("""{ "Name": "Linea1", "Plc": { "Test": { "Host": "plc" } } }""")]
    [InlineData("{ not json")]
    public async Task AFileWithoutAUsableLink_IsRefused_WithoutAskingThePlc(string text)
    {
        await _folder.WriteAsync("line1", text, Ct);
        var browser = new StandInBrowser(_ => true, Blocks);

        BrowseAnswer answer = await Browsing(browser).ChildrenAsync("line1", null, Ct);

        Assert.Equal(BrowseStatus.NoLink, answer.Status);
        Assert.Empty(browser.Browsed);
    }

    // The PLC browsed is the one the saved file names, as its section says, even
    // when the file's transactions are not valid yet: the editor fills a
    // draft. A missing or blank node is the PLC's root, tried with null, ""
    // and "  "; any other id is passed as it is.
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("\"Types\"", "\"Types\"")]
    public async Task ThePlcOfTheSavedDraft_IsBrowsed_FromTheNodeAsked(string? node, string? asked)
    {
        await SaveAsync("line1", TestStation.Config("Linea1") with
        {
            Plc = TestStation.Plc("plc"),
            Transactions = [new TransactionConfig(Name: "", Start: null, Variables: null, Steps: null)]
        });
        var browser = new StandInBrowser(_ => true, Blocks);

        BrowseAnswer answer = await Browsing(browser).ChildrenAsync("line1", node, Ct);

        Assert.Equal(BrowseStatus.Found, answer.Status);
        Assert.Equal(
            [("Linea1", TestStation.Controller, new TestConnection(Machine: "plc"), asked)],
            browser.Browsed.Select(each => (each.Plc.StationName, each.Plc.Controller.Name, each.Plc.Connection, each.Address)));
    }

    // A level is asked for no more children than a transaction can name:
    // more could never be picked whole, and would cost the PLC a longer
    // browse for nothing.
    [Fact]
    public async Task ALevel_IsAskedForNoMoreThanATransactionNames()
    {
        await SaveAsync("line1", TestStation.Config());
        var browser = new StandInBrowser(_ => true, Blocks);

        await Browsing(browser).ChildrenAsync("line1", null, Ct);

        Assert.Equal([ProgramParser.MaxTags], browser.Limits);
    }

    // The PLC's three answers come through as they are: the children, a PLC
    // that could not be reached with the reason, and a node it does not
    // have. Mixing them up would show a broken network as an empty block.
    [Fact]
    public async Task ThePlcsAnswer_ComesThroughAsItIs()
    {
        await SaveAsync("line1", TestStation.Config());

        BrowseAnswer found = await Browsing(new StandInBrowser(_ => true, Blocks)).ChildrenAsync("line1", null, Ct);
        BrowseAnswer unreachable = await Browsing(new StandInBrowser(_ => true, new PlcUnreachable("Certificate not trusted."))).ChildrenAsync("line1", null, Ct);
        BrowseAnswer unknown = await Browsing(new StandInBrowser(_ => true, new PlcNodeUnknown())).ChildrenAsync("line1", "\"Gone\"", Ct);

        Assert.Equal(new BrowseAnswer(BrowseStatus.Found, Blocks), found);
        Assert.Equal(new BrowseAnswer(BrowseStatus.Unreachable, Detail: "Certificate not trusted."), unreachable);
        Assert.Equal(BrowseStatus.NodeUnknown, unknown.Status);
    }

    // A PLC that does not give a level within the wait is a wait that ran
    // out, not an error and not an endless panel: tried with a wait of
    // 300 ms against a PLC that never answers, which has to be over within
    // the test's own ten seconds.
    [Fact]
    public async Task APlcThatDoesNotAnswer_TimesOut_AfterTheWait()
    {
        await SaveAsync("line1", TestStation.Config());

        Task<BrowseAnswer> browsing = Browsing(new StandInBrowser(_ => true, wait: TimeSpan.FromMilliseconds(300))).ChildrenAsync("line1", null, Ct);

        Assert.Same(browsing, await Task.WhenAny(browsing, Task.Delay(TimeSpan.FromSeconds(10), Ct)));
        Assert.Equal(BrowseStatus.TimedOut, (await browsing).Status);
    }

    // The caller going away - a closed page - is a cancellation, for a level
    // and for the list, never a PLC that did not answer in time.
    [Fact]
    public async Task TheCallerGoingAway_IsACancellation_NotATimeout()
    {
        await SaveAsync("line1", TestStation.Config());
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        gone.CancelAfter(TimeSpan.FromMilliseconds(100));
        PlcBrowsing browsing = Browsing(new StandInBrowser(_ => null, wait: TimeSpan.FromSeconds(30)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => browsing.ChildrenAsync("line1", null, gone.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => browsing.ListAsync(gone.Token));
    }

    // A string's length is asked of the PLC the saved draft names, and the
    // log holds who asked, of which station and variable, then what came of
    // it, pointing back at the question. Risk: a write sent to a plant with
    // no trace of who sent it.
    [Fact]
    public async Task AStringLength_IsAskedOfTheSavedPlc_AndLoggedBeforeAndAfter()
    {
        await SaveAsync("line1", TestStation.Config("Linea1").ReachedAt("plc"));
        var browser = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));

        LengthAnswer answer = await Browsing(browser).StringLengthAsync("line1", Text, By, Ct);

        Assert.Equal(new LengthAnswer(BrowseStatus.Found, 30, 9), answer);
        Assert.Equal(
            [("Linea1", TestStation.Controller, new TestConnection(Machine: "plc"), Text)],
            browser.Measured.Select(each => (each.Plc.StationName, each.Plc.Controller.Name, each.Plc.Connection, each.Address)));
        AuditEntry[] entries = await EntriesAsync();
        Assert.Equal([AuditAction.StringLengthAsked, AuditAction.StringLengthAnswered], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal(("line1", By), (entry.Target, entry.Actor)));
        Assert.Equal(Text, entries[0].Detail);
        Assert.Equal("30 characters; probes sent: 9", entries[1].Detail);
        Assert.Equal(entries[0].Sequence, entries[1].Refers);
    }

    // An address longer than any a PLC could have is one it does not have:
    // nothing is sent and nothing goes into the log, while the longest one is
    // still asked. Risk: whoever may edit filling the audit log, which is never
    // emptied, a few megabytes at each question.
    [Fact]
    public async Task AStringLength_AtAnAddressNoPlcHas_IsNeitherAskedNorLogged()
    {
        await SaveAsync("line1", TestStation.Config());
        var browser = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));

        Reply tooLong = await StationAnswers.LengthAsync(Browsing(browser), "line1", new string('a', 4097), By, Ct);

        Assert.True(tooLong.Failed);
        Assert.Empty(browser.Measured);
        Assert.Empty(await EntriesAsync());
        Assert.Equal(200, (await StationAnswers.LengthAsync(Browsing(browser), "line1", new string('a', 4096), By, Ct)).Status);
    }

    // A length that is found is answered as a success, with the length and
    // the probes it took, which the page shows: tried with a length of 30
    // found in 9 probes. Risk: a length found and still answered as a
    // refusal, or without the number the person needs.
    [Fact]
    public async Task AStringLengthFound_IsASuccessWithTheLengthAndTheProbes()
    {
        await SaveAsync("line1", TestStation.Config());
        var browser = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));

        Reply reply = await StationAnswers.LengthAsync(Browsing(browser), "line1", Text, By, Ct);

        Assert.Equal(200, reply.Status);
        Assert.Null(reply.Refusal);
        Assert.Equal("""{"length":30,"probes":9}""", JsonSerializer.Serialize(reply.Value));
    }

    public static TheoryData<PlcBrowse, BrowseStatus, string> Unfound => new()
    {
        { new PlcLengthUnknown(PlcLengthFailure.NotAString, "Int", 0), BrowseStatus.NotAString, "NotAString: Int; probes sent: 0" },
        { new PlcLengthUnknown(PlcLengthFailure.NotWritable, "String", 0), BrowseStatus.NotWritable, "NotWritable: String; probes sent: 0" },
        { new PlcLengthUnknown(PlcLengthFailure.Unanswered, "BadIndexRangeNoData to a value of 255 characters", 1), BrowseStatus.LengthUnanswered, "LengthUnanswered: BadIndexRangeNoData to a value of 255 characters; probes sent: 1" },
        { new PlcLengthUnknown(PlcLengthFailure.Written, "Good to a value of 128 characters", 2), BrowseStatus.Written, "Written: Good to a value of 128 characters; probes sent: 2" },
        { new PlcUnreachable("Certificate not trusted."), BrowseStatus.Unreachable, "Unreachable: Certificate not trusted.; probes sent: 0" },
        { new PlcNodeUnknown(), BrowseStatus.NodeUnknown, "NodeUnknown; probes sent: 0" }
    };

    // Every way the length is not found comes through as its own status,
    // with the PLC's detail and the probes sent, and goes into the log as
    // the answer: tried with each failure the engine names, an unreachable
    // PLC and an unknown node. Risk: a PLC that took a probe as a write
    // shown, or logged, as one that merely did not answer.
    [Theory]
    [MemberData(nameof(Unfound))]
    public async Task AStringLengthNotFound_SaysWhy_AndIsLogged(PlcBrowse given, BrowseStatus status, string logged)
    {
        await SaveAsync("line1", TestStation.Config());

        LengthAnswer answer = await Browsing(new StandInBrowser(_ => true, length: given)).StringLengthAsync("line1", Text, By, Ct);

        Assert.Equal(status, answer.Status);
        Assert.Null(answer.Length);
        Assert.Equal(logged, (await EntriesAsync())[^1].Detail);
    }

    // A station with no saved file, or one that does not say how to reach
    // its PLC, is refused before the PLC is asked and before the log, since
    // nothing is sent. Risk: a probe sent to an address no file gives.
    [Fact]
    public async Task AStringLength_OfNoUsableStation_IsRefusedWithoutAsking()
    {
        await SaveAsync("blank", TestStation.Config().ReachedAt(""));
        var browser = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));

        Assert.Equal(BrowseStatus.NoStation, (await Browsing(browser).StringLengthAsync("nowhere", Text, By, Ct)).Status);
        Assert.Equal(BrowseStatus.NoLink, (await Browsing(browser).StringLengthAsync("blank", Text, By, Ct)).Status);
        Assert.Empty(browser.Measured);
        Assert.Empty(await EntriesAsync());
    }

    // When the log cannot be written, no probe is sent: the question has to
    // be in the log before anything reaches the PLC. Risk: writes to a plant
    // that the audit trail never holds.
    [Fact]
    public async Task AStringLength_IsNotAsked_WhenTheLogCannotBeWritten()
    {
        await SaveAsync("line1", TestStation.Config());
        string blocked = Path.Combine(_directory, "blocked");
        await File.WriteAllTextAsync(blocked, "a file where the folder of the log should be", Ct);
        using var audit = new AuditLog(blocked, TestSeal.In(_directory), TimeProvider.System);
        var browser = new StandInBrowser(_ => true, length: new PlcStringLength(30, 9));

        await Assert.ThrowsAsync<AuditUnavailableException>(
            () => new PlcBrowsing(_folder, Protocols(browser, browser), TestCatalog.Instance, audit, _aliases, _clock).StringLengthAsync("line1", Text, By, Ct));

        Assert.Empty(browser.Measured);
    }

    // A PLC that does not answer within the wait times out, and the caller
    // going away is a cancellation; either way the log holds that the
    // question got no answer and how many probes had gone out. Tried with 3
    // probes sent and then a wait of 300 ms, and with a caller gone once 3
    // probes were sent, with a wait of 30 s. Risk: a question in the log
    // with nothing after it, or writes that reached the plant counted as
    // none.
    [Fact]
    public async Task AStringLength_WithoutAnAnswer_IsLoggedAsSuch()
    {
        await SaveAsync("line1", TestStation.Config());

        LengthAnswer late = await Browsing(new StandInBrowser(_ => true, probes: 3, wait: TimeSpan.FromMilliseconds(300))).StringLengthAsync("line1", Text, By, Ct);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Browsing(new StandInBrowser(_ => true, probes: 3, wait: TimeSpan.FromSeconds(30), probed: gone.Cancel)).StringLengthAsync("line1", Text, By, gone.Token));

        Assert.Equal(new LengthAnswer(BrowseStatus.TimedOut, Probes: 3), late);
        Assert.Equal(
            ["TimedOut; probes sent: 3", "Abandoned before the PLC answered; probes sent: 3"],
            (await EntriesAsync()).Where(entry => entry.Action == AuditAction.StringLengthAnswered).Select(entry => entry.Detail));
    }

    // Probes sent before the link dropped are counted in the answer and in the
    // log's entry. Risk: the log saying no write reached a plant that got some.
    [Fact]
    public async Task ProbesSentBeforeTheLinkDropped_AreCounted()
    {
        await SaveAsync("line1", TestStation.Config());

        LengthAnswer answer = await Browsing(new StandInBrowser(_ => true, length: new PlcUnreachable("Gone."), probes: 2)).StringLengthAsync("line1", Text, By, Ct);

        Assert.Equal(new LengthAnswer(BrowseStatus.Unreachable, Probes: 2, Detail: "Gone."), answer);
        Assert.Contains(await EntriesAsync(), entry => entry.Detail == "Unreachable: Gone.; probes sent: 2");
    }

    // The test protocol at work, browsing and probing with what is given, or
    // not at all; its PLCs never connect, which browsing never asks.
    private static PlcProtocols Protocols(IPlcBrowser? browser, IPlcLengthProbe? probe) =>
        new([new TestRunningProtocol(TestCatalog.Protocol, new UnreachablePlc(), browser: browser, lengthProbe: probe)]);

    private PlcBrowsing Browsing(StandInBrowser browser) => new(_folder, Protocols(browser, browser), TestCatalog.Instance, _audit, _aliases, _clock);

    private async Task<AuditEntry[]> EntriesAsync() =>
        [.. (await _audit.FindAsync(new AuditQuery(Limit: AuditLog.MaxResults), Ct)).OrderBy(entry => entry.Sequence)];

    private Task SaveAsync(string id, StationConfig config) => _folder.WriteAsync(id, StationConfigJson.Serialize(config), Ct);
}
