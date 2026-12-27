using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Stations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The versions applying makes, how they are read, and going back to one. The
// engine behind the editor is the real supervisor, with PLCs that never answer.
public sealed class StationVersionsTest : IAsyncDisposable
{
    private const string Because = "Commissioning";

    private static readonly AuditActor By = new("mario", AuditActor.Session, "10.0.0.7");

    private static readonly PieceCatalog Matching = TestCatalog.With(signatures: new StandInReader(new SignatureFound(TestStation.Signature)));

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-versions-").FullName;
    private readonly StationSupervisor _supervisor;
    private readonly AuditLog _audit;
    private readonly StationFolder _folder;
    private readonly VersionFolder _files;
    private readonly OnlineStations _online = new(new Dictionary<string, StationSource>());
    private readonly StationEditor _editor;
    private readonly StationVersions _versions;

    public StationVersionsTest()
    {
        _supervisor = new StationSupervisor(new UnreachablePlc(), new NoDatabase(), new EngineState([]), NullLoggerFactory.Instance, new StationWaits { Backoff = TimeSpan.FromSeconds(10) });
        _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);
        _folder = TestStationFolder.In(_directory);
        _files = TestStationFolder.VersionsIn(_directory);
        _editor = new StationEditor(
            _folder,
            TestStationFolder.OnlineIn(_directory),
            _files,
            _online,
            TestStationFolder.FourEyesIn(_directory),
            TestStationFolder.ApprovalsIn(_directory, _online),
            _supervisor,
            new OneSecret(TestStation.Credential),
            new SignatureCheck(),
            _audit,
            Matching,
            new LogAliases());
        _versions = new StationVersions(_files, _folder, _online, Matching);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _editor.Dispose();
        _audit.Dispose();
        await _supervisor.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    // Every time a station is applied its exact text is kept as a version,
    // numbered from 1, with who applied it, why, and the time of the audit
    // log's entry; the answer and the entry give its number. A save makes
    // none. Risk: a text that ran on the plant and cannot be found again, or a
    // history that does not agree with the audit log.
    [Fact]
    public async Task Applying_KeepsAVersion_AndSavingDoesNot()
    {
        await SaveAsync("line1", TestStation.Config());
        EditOutcome first = await _editor.ApplySavedAsync(_directory, "line1", By, "  First run ", Ct);
        string ran = _online.ById("line1")!.Json;
        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.2"));
        Assert.Single(_files.AllOf("line1"));
        EditOutcome second = await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal((1, 2), (first.Version, second.Version));
        Assert.Equal([2, 1], _files.AllOf("line1").Select(version => version.Number));
        AuditEntry entry = (await _audit.FindAsync(new AuditQuery(), Ct)).Last(each => each.Action == AuditAction.StationApplied);
        Assert.Equal(new StationVersion(new VersionOrigin(entry.Time, "mario", "First run", null, null), ran), _files.Open("line1", 1).Version);
        Assert.Equal("\"Linea1\"; version 1", entry.Detail);
    }

    // The entry of applying quotes the station's name, its own quotes marked,
    // so nothing in the name reads as a part of the entry: tried with a name
    // that says who approved. Risk: an approval nobody gave read in the audit
    // log, from whoever may name a station.
    [Fact]
    public async Task AStationsName_StaysANameInTheAuditLog()
    {
        await SaveAsync("line1", TestStation.Config() with { Name = "Linea1\"; approved by Olga" });

        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal("\"Linea1\\\"; approved by Olga\"; version 1", (await _audit.FindAsync(new AuditQuery(), Ct))[0].Detail);
    }

    // Going back to a version runs its exact text, now and at the next start,
    // and makes a new version that says which one it came from; the log has an
    // entry of its own kind, with what changed on the plant; the saved file is
    // left as it was. Risk: a night's way out that throws away the change
    // somebody was half way through, or a version written over.
    [Fact]
    public async Task GoingBack_RunsTheVersionAsANewOne_AndLeavesTheSavedFile()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        string first = _online.ById("line1")!.Json;
        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.2"));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config() with { Plc = null });
        string saved = (await _folder.ReadAsync("line1", Ct))!;

        EditOutcome outcome = await _editor.ApplyVersionAsync("line1", 1, By, "Scrap since the change", Ct);

        Assert.Equal((EditStatus.Done, 3), (outcome.Status, outcome.Version));
        Assert.Equal(first, _online.ById("line1")!.Json);
        Assert.Equal(first, StationSet.Load(_directory, TestStationFolder.SealOf(_directory), Matching).Sources["Linea1"].Json);
        Assert.Equal(saved, await _folder.ReadAsync("line1", Ct));
        StationVersion made = _files.Open("line1", 3).Version!;
        Assert.Equal((first, 1, "Scrap since the change"), (made.Text, made.Origin.From, made.Origin.Reason));
        AuditEntry entry = (await _audit.FindAsync(new AuditQuery(), Ct))[0];
        Assert.Equal((AuditAction.StationVersionApplied, "line1", "\"Linea1\"; version 3, from version 1"), (entry.Action, entry.Target, entry.Detail));
        Assert.Equal(TestStation.HostPath, Assert.Single(entry.Changes!).Field);
    }

    // Going back passes the checks any text passes before it runs: a reason,
    // and here a name another file has taken since. Refused, nothing runs,
    // no version is made and no entry written. Risk: a way onto the plant
    // around the checks of applying.
    [Fact]
    public async Task GoingBack_PassesTheChecksOfApplying()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await _editor.TakeOfflineAsync("Linea1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config("Renamed"));
        await SaveAsync("line2", TestStation.Config());
        int logged = (await _audit.FindAsync(new AuditQuery(), Ct)).Count;

        EditOutcome unexplained = await _editor.ApplyVersionAsync("line1", 1, By, " ", Ct);
        EditOutcome taken = await _editor.ApplyVersionAsync("line1", 1, By, Because, Ct);

        Assert.Equal(StationErrorCodes.ReasonRequired, Assert.Single(unexplained.Errors).Code);
        Assert.Equal((EditStatus.Invalid, StationCodes.StationNameClash), (taken.Status, Assert.Single(taken.Errors).Code));
        Assert.Empty(_supervisor.Stations);
        Assert.Single(_files.AllOf("line1"));
        Assert.Equal(logged, (await _audit.FindAsync(new AuditQuery(), Ct)).Count);
    }

    // A version that is not there is said to be missing, and one whose file
    // will not open to be unreadable, by every way of asking for it; the
    // list still shows the second, and the next version takes a number above
    // it. Tried with a file altered by one byte. Risk: a damaged file taken
    // for a version that never was, or written over.
    [Fact]
    public async Task AVersionMissing_OrThatWillNotOpen_IsSaidToBeSo()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        string file = Path.Combine(VersionFolder.DirectoryIn(_directory), VersionFolder.FileName("line1", 1));
        byte[] content = await File.ReadAllBytesAsync(file, Ct);
        content[^1] ^= 1;
        await File.WriteAllBytesAsync(file, content, Ct);

        EditOutcome missing = await _editor.ApplyVersionAsync("line1", 7, By, Because, Ct);
        EditOutcome damaged = await _editor.ApplyVersionAsync("line1", 1, By, Because, Ct);

        Assert.Equal((EditStatus.NotFound, StationErrorCodes.NoVersion), (missing.Status, Assert.Single(missing.Errors).Code));
        Assert.Equal((EditStatus.Invalid, StationCodes.FileUnreadable), (damaged.Status, Assert.Single(damaged.Errors).Code));
        Assert.Equal((404, 422), (_versions.Read("line1", 7).Status, _versions.Read("line1", 1).Status));
        Assert.Equal((404, 422), ((await _versions.CompareAsync("line1", 7, Ct)).Status, (await _versions.CompareAsync("line1", 1, Ct)).Status));
        Assert.Equal(new VersionSummary(1, null, false), Assert.Single(_versions.ListOf("line1")!));
        Assert.Equal(2, (await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct)).Version);
        Assert.Equal(content, await File.ReadAllBytesAsync(file, Ct));
    }

    // A station whose version cannot be written is not applied: what ran goes
    // on, the next start runs it too, and the log says the change failed.
    // Risk: a full disk putting on the plant a text nobody could come back to.
    [Fact]
    public async Task Applying_WhenTheVersionCannotBeWritten_LeavesWhatRuns()
    {
        await SaveAsync("line1", TestStation.Config());
        await File.WriteAllTextAsync(VersionFolder.DirectoryIn(_directory), "a file where the folder should be", Ct);

        await Assert.ThrowsAnyAsync<IOException>(() => _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct));

        Assert.Empty(_supervisor.Stations);
        Assert.False(TestStationFolder.OnlineIn(_directory).Holds("line1"));
        Assert.Equal(AuditAction.ChangeFailed, (await _audit.FindAsync(new AuditQuery(), Ct))[0].Action);
    }

    // The list marks the version that runs: the newest with the running text,
    // when an older one has it too, and none once the station is offline.
    // Risk: a person going back to the version already running, or taking a
    // stopped station for one at work.
    [Fact]
    public async Task TheList_MarksTheOneThatRuns()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.2"));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await _editor.ApplyVersionAsync("line1", 1, By, Because, Ct);

        Assert.Equal([(3, true), (2, false), (1, false)], _versions.ListOf("line1")!.Select(version => (version.Number, version.Online)));
        Assert.True(Assert.IsType<VersionDetail>(_versions.Read("line1", 3).Value).Online);
        Assert.False(Assert.IsType<VersionDetail>(_versions.Read("line1", 1).Value).Online);

        await _editor.TakeOfflineAsync("Linea1", By, Because, Ct);

        Assert.DoesNotContain(_versions.ListOf("line1")!, version => version.Online);
    }

    // A deleted station keeps its versions, and going back to one puts it to
    // work again; a station never applied has none yet, and an id nothing is
    // known of is not found, one no file can have included. Risk: a station
    // deleted by mistake lost for good, or a mistyped id read as a station
    // with no history.
    [Fact]
    public async Task ADeletedStation_KeepsItsVersions_AndAnUnknownOneHasNoList()
    {
        await SaveAsync("line1", TestStation.Config());
        await SaveAsync("draft", TestStation.Config("Draft"));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await _editor.TakeOfflineAsync("Linea1", By, Because, Ct);
        await _editor.DeleteAsync("line1", By, Because, Ct);

        Assert.Single(_versions.ListOf("line1")!);
        Assert.Empty(_versions.ListOf("draft")!);
        Assert.Null(_versions.ListOf("nowhere"));
        Assert.Null(_versions.ListOf("../draft"));
        Assert.Equal(EditStatus.Done, (await _editor.ApplyVersionAsync("line1", 1, By, Because, Ct)).Status);
        Assert.NotNull(_supervisor.Find("Linea1"));
    }

    // A station's versions are its own: an id that begins with another's and
    // goes on with a dot and a number is not taken for it. Risk: a version of
    // one line put to work on another.
    [Fact]
    public async Task TheVersionsOfIdsAlike_AreKeptApart()
    {
        await SaveAsync("line", TestStation.Config());
        await SaveAsync("line.1", TestStation.Config("Other"));
        await _editor.ApplySavedAsync(_directory, "line", By, Because, Ct);
        await _editor.ApplySavedAsync(_directory, "line.1", By, Because, Ct);
        await _editor.ApplySavedAsync(_directory, "line.1", By, Because, Ct);

        Assert.Equal([1], _files.AllOf("line").Select(version => version.Number));
        Assert.Equal([2, 1], _files.AllOf("LINE.1").Select(version => version.Number));
        Assert.Equal("Linea1", StationReader.NameIn(_files.Open("line", 1).Version!.Text));
    }

    // A version is compared with what runs and with the saved file, field by
    // field, the version's value first; a side there is not is null, never an
    // empty list, which would say that nothing differs.
    [Fact]
    public async Task AVersion_IsComparedWithBothSides()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.2"));

        VersionComparison both = await ComparedAsync("line1", 1);
        Assert.Empty(both.Online!);
        Assert.Equal(
            new VersionDifference(TestStation.HostPath, $"\"{TestProtocol.Completed("plc")}\"", $"\"{TestProtocol.Completed("10.0.0.2")}\""),
            Assert.Single(both.Offline!));

        await _editor.TakeOfflineAsync("Linea1", By, Because, Ct);
        await _editor.DeleteAsync("line1", By, Because, Ct);

        Assert.Equal(new VersionComparison(null, null), await ComparedAsync("line1", 1));
    }

    private async Task<VersionComparison> ComparedAsync(string id, int number) =>
        Assert.IsType<VersionComparison>((await _versions.CompareAsync(id, number, Ct)).Value);

    private async Task SaveAsync(string id, StationConfig config)
    {
        using JsonDocument body = JsonDocument.Parse(StationConfigJson.Serialize(config));
        Assert.Equal(EditStatus.Done, (await _editor.SaveAsync(id, body.RootElement, null, By, Ct)).Status);
    }
}
