using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The stations as the page shows them: the list, one station's detail and the
// comparison of its two sides, read from files written as the editor writes
// them and from what runs.
public sealed class StationOverviewTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-overview-").FullName;
    private readonly StationFolder _folder;
    private readonly OnlineStations _online = new(new Dictionary<string, StationSource>());
    private readonly StationOverview _overview;

    public StationOverviewTest()
    {
        _folder = TestStationFolder.In(_directory);
        _overview = new StationOverview(_folder, _online, TestStationFolder.ApprovalsIn(_directory, _online), TestCatalog.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // Neither a file nor a running station by that id: nothing to show and
    // nothing to compare, rather than an empty station.
    [Fact]
    public async Task AStationThatIsNeitherOfflineNorOnline_IsNotFound()
    {
        Assert.Null(await _overview.GetAsync("nowhere", Ct));
        Assert.Null(await _overview.CompareAsync("nowhere", Ct));
    }

    // What does not stop a station but is probably a mistake reaches the
    // person editing it, beside the errors.
    [Fact]
    public async Task Detail_CarriesTheWarnings_BesideTheErrors()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        StepConfig readsMore = new(Read: new ReadStepConfig(null, [
            new ReadTagConfig("In", "Plc/In", "Count"),
            new ReadTagConfig("Unused", "Plc/Unused", "Count")]));
        await SaveAsync("line1", config with { Transactions = [transaction with { Steps = [readsMore, .. transaction.Steps!.Skip(1)] }] });

        StationDetail detail = (await _overview.GetAsync("line1", Ct))!;

        Assert.Empty(detail.Errors);
        ConfigurationError warning = Assert.Single(detail.Warnings);
        Assert.Contains("'Unused'", warning.Message, StringComparison.Ordinal);
    }

    // Credential names do not tell case apart: two spellings of one name are
    // one credential, which the person who wrote them may not have meant.
    [Fact]
    public async Task TwoSpellingsOfOneCredential_AreFlagged()
    {
        await SaveAsync("line1", TestStation.Config().UsingCredential("PlantDb"));
        await SaveAsync("line2", TestStation.Config("Linea2").UsingCredential("PLANTDB"));
        await SaveAsync("line3", TestStation.Config("Linea3").UsingCredential("PlantDb"));

        StationDetail flagged = (await _overview.GetAsync("line1", Ct))!;
        StationDetail alike = (await _overview.GetAsync("line3", Ct))!;

        ConfigurationError warning = Assert.Single(flagged.Warnings);
        Assert.Equal(DatabaseLink.CredentialPath, warning.Path);
        Assert.Contains("line2.sealed", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(alike.Warnings, item => item.Message.Contains("line1.sealed", StringComparison.Ordinal));
    }

    // A station never applied lists every field of its file, each field
    // absent on the running side, and so does a running station whose file
    // is gone; the comparison never answers "nothing differs" for them,
    // which would tell whoever reads it (a person or an AI) that applying
    // changes nothing.
    [Fact]
    public async Task Compare_WithOneSideMissing_ListsTheWholeOtherSide()
    {
        await SaveAsync("line1", TestStation.Config());
        _online.Set(new OnlineStation("Linea2", "line2", StationConfigJson.Serialize(TestStation.Config("Linea2"))));

        StationComparison neverApplied = (await _overview.CompareAsync("line1", Ct))!;
        StationComparison fileGone = (await _overview.CompareAsync("line2", Ct))!;

        Assert.Contains(neverApplied.Differences, difference => difference.Path == "Plc" && difference.Online is null && difference.Offline is not null);
        Assert.Contains(fileGone.Differences, difference => difference.Path == "Plc" && difference.Online is not null && difference.Offline is null);
    }

    // A station that runs after its file was deleted has no file to be
    // unreadable: its page shows no error about one, and its file side is
    // empty. Risk: a person told that a file will not open when there is no
    // file, and sent to mend what is not there.
    [Fact]
    public async Task ARunningStationWithoutItsFile_HasNoUnreadableFileError()
    {
        _online.Set(new OnlineStation("Linea1", "line1", StationConfigJson.Serialize(TestStation.Config())));

        StationDetail detail = (await _overview.GetAsync("line1", Ct))!;

        Assert.Null(detail.Offline);
        Assert.Empty(detail.Errors);
    }

    // Each entry in the list shows the PLC endpoint and the number of
    // transactions of the station. The person chooses a station from this
    // list and needs both to recognise it.
    [Fact]
    public async Task List_TellsWhereEachPlcIsAndHowManyTransactions()
    {
        await SaveAsync("line1", TestStation.Config());

        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));

        Assert.Equal((TestStation.Host, 1), (summary.Endpoint, summary.Transactions));
    }

    // Each entry also counts the transactions whose start condition is read
    // by Overclock, as the file writes them: tried with three transactions,
    // one subscribed, one at 10 ms and one at 7 ms, which the engine refuses
    // but the file still asks for, so 2. The tile says the PLC is polled
    // harder; a count that missed one would hide it.
    [Fact]
    public async Task List_CountsTheTransactionsWithOverclock()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig plain = config.Transactions![0]!;
        await SaveAsync("line1", config with { Transactions = [plain, plain with { Name = "Fast", Overclock = 10 }, plain with { Name = "Odd", Overclock = 7 }] });

        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));

        Assert.Equal((3, 2), (summary.Transactions, summary.Overclocked));
    }

    // A running station whose file has been deleted stays in the list, marked
    // as having no file and with nothing to compare, until somebody takes it
    // offline: a station that vanished from the list while still running
    // would leave the plant doing what nobody can see.
    [Fact]
    public async Task ARunningStationWithoutItsFile_StaysInTheList()
    {
        _online.Set(new OnlineStation("Linea1", "line1", StationConfigJson.Serialize(TestStation.Config())));

        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));

        Assert.Equal(("line1", "Linea1", false, null as bool?, TestStation.Host, 1), (summary.Id, summary.Online, summary.OnDisk, summary.Differs, summary.Endpoint, summary.Transactions));
    }

    private Task SaveAsync(string id, StationConfig config) => _folder.WriteAsync(id, StationConfigJson.Serialize(config), Ct);
}
