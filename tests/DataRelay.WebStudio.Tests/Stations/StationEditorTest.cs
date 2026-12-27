using System.Text;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// Offline, online, and the way between them. The engine behind the editor is
// the real supervisor, with PLCs that never answer.
public sealed class StationEditorTest : IAsyncDisposable
{
    private const string Because = "Commissioning";

    private static readonly AuditActor By = new("mario", AuditActor.Session, "10.0.0.7");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-editor-").FullName;
    private readonly StationSupervisor _supervisor;
    private readonly AuditLog _audit;
    private readonly StationEditor _editor;
    private readonly StationOverview _overview;
    private readonly LogAliases _aliases = new();

    public StationEditorTest()
    {
        _supervisor = new StationSupervisor(new UnreachablePlc(), new NoDatabase(), new EngineState([]), NullLoggerFactory.Instance, new StationWaits { Backoff = TimeSpan.FromSeconds(10) });
        _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);
        StationFolder folder = TestStationFolder.In(_directory);
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        _overview = new StationOverview(folder, online, TestStationFolder.ApprovalsIn(_directory, online), Matching);
        _editor = new StationEditor(
            folder,
            TestStationFolder.OnlineIn(_directory),
            TestStationFolder.VersionsIn(_directory),
            online,
            TestStationFolder.FourEyesIn(_directory),
            TestStationFolder.ApprovalsIn(_directory, online),
            _supervisor,
            new OneSecret(TestStation.Credential),
            new SignatureCheck(),
            _audit,
            Matching,
            _aliases);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A database that declares dbo.Echo as the test station calls it.
    private static readonly PieceCatalog Matching = TestCatalog.With(signatures: new StandInReader(new SignatureFound(TestStation.Signature)));

    // Saving writes the station's file and does not run it: the engine sees
    // nothing until the station is applied. Otherwise every save of a draft
    // would change what runs on the plant.
    [Fact]
    public async Task Save_WritesTheFileOfflineOnly()
    {
        EditOutcome outcome = await SaveAsync("line1", TestStation.Config());

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.Empty(outcome.Errors);
        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.Equal(("line1", "Linea1", null as string), (summary.Id, summary.Name, summary.Online));
        Assert.Null(_supervisor.Find("Linea1"));
    }

    // A saved station holds its PLC's address as the station's protocol
    // completes what a person typed, since the page and an assistant send it
    // as typed. Risk: a station that cannot connect because only an address
    // was typed, or a page that keeps its own copy of how a protocol writes
    // an address.
    [Fact]
    public async Task Save_HoldsTheAddressAsTheProtocolCompletesIt()
    {
        await SaveAsync("line1", TestStation.Config().ReachedAt(" 10.0.5.40 "));

        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.Equal(TestProtocol.Completed("10.0.5.40"), summary.Endpoint);
        Assert.NotEqual("10.0.5.40", summary.Endpoint);
    }

    // A station saved under its id in another case is the same station, saved
    // again: one file, one entry in the list, and the log names it as before.
    // Risk: on a disk that tells case apart, a second file for the same id,
    // after which the list of stations fails for everybody.
    [Fact]
    public async Task Save_UnderAnotherCaseOfItsId_IsTheSameStation()
    {
        await SaveAsync("line1", TestStation.Config());
        EditOutcome outcome = await SaveAsync("LINE1", TestStation.Config().ReachedAt("10.0.5.41"));

        Assert.Equal(EditStatus.Done, outcome.Status);
        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.Equal(("line1", TestProtocol.Completed("10.0.5.41")), (summary.Id, summary.Endpoint));
        Assert.All(await _audit.FindAsync(new AuditQuery(Action: AuditAction.StationSaved), Ct), entry => Assert.Equal("line1", entry.Target));
    }

    // A draft that would not run is still kept: losing half an hour of work
    // because one field is missing helps nobody.
    [Fact]
    public async Task Save_StationThatWouldNotRun_IsKeptWithItsErrors()
    {
        EditOutcome outcome = await SaveAsync("line1", TestStation.Config().ReachedAt(""));

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.Contains(outcome.Errors, error => error.Path == TestStation.HostPath);
        Assert.True(File.Exists(Path.Combine(_directory, "line1.sealed")));
    }

    // A body that is not a station is rejected and no file is written.
    // Otherwise a wrong request could leave a file that the engine cannot
    // read.
    [Fact]
    public async Task Save_SomethingThatIsNotAStation_IsRefused()
    {
        using JsonDocument body = JsonDocument.Parse("""{ "nope": 1 }""");

        EditOutcome outcome = await _editor.SaveAsync("line1", body.RootElement, null, By, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.False(File.Exists(Path.Combine(_directory, "line1.sealed")));
    }

    // A station id that is not a safe file name (a path outside the folder, a
    // hidden name, a device name, a slash) is rejected and nothing is
    // written. Otherwise a crafted id could write outside the configuration
    // folder.
    [Theory]
    [InlineData("../escape")]
    [InlineData(".hidden")]
    [InlineData("CON")]
    [InlineData("a/b")]
    public async Task Save_UnderANameThatIsNotASafeFileName_IsRefused(string id)
    {
        EditOutcome outcome = await SaveAsync(id, TestStation.Config());

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    // A save made from a file that somebody has changed since, or deleted, is
    // refused as a conflict and leaves the file and the audit log as they
    // are; one made from the file as it is goes in, and so does the next,
    // made from the stamp the save answered. Risk: two people with the same
    // station open, and the last to save undoes the other's work without
    // either of them knowing.
    [Fact]
    public async Task Save_MadeFromAFileChangedSince_IsRefused()
    {
        string opened = (await SaveAsync("line1", TestStation.Config())).Stamp!;
        Assert.Equal(opened, (await _overview.GetAsync("line1", Ct))!.Stamp);

        EditOutcome first = await SaveAsync("line1", TestStation.Config("First"), opened);
        int logged = LoggedLines();
        EditOutcome second = await SaveAsync("line1", TestStation.Config("Second"), opened);

        Assert.Equal(EditStatus.Done, first.Status);
        Assert.Equal((EditStatus.Conflict, StationErrorCodes.ChangedMeanwhile), (second.Status, Assert.Single(second.Errors).Code));
        Assert.Equal("First", Assert.Single(await _overview.ListAsync(Ct)).Name);
        Assert.Equal(logged, LoggedLines());

        EditOutcome again = await SaveAsync("line1", TestStation.Config("Again"), first.Stamp);
        Assert.Equal(EditStatus.Done, again.Status);

        await _editor.DeleteAsync("line1", By, Because, Ct);
        Assert.Equal(EditStatus.Conflict, (await SaveAsync("line1", TestStation.Config(), again.Stamp)).Status);
        Assert.Empty(await _overview.ListAsync(Ct));
    }

    // Saving a station whose name another file already uses reports an error
    // on the name that names that file. Two stations of one name could not
    // both be run, and the person must know which to change.
    [Fact]
    public async Task Save_ANameAnotherFileUses_SaysWhichFile()
    {
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await SaveAsync("copy", TestStation.Config());

        Assert.Contains(outcome.Errors, error => error.Path == "Name" && error.Message.Contains("line1.sealed", StringComparison.Ordinal));
    }

    // Files that carry no name, or only blanks, do not claim one name between
    // them: saving the second reports no name clash. Tried with no name and
    // with a blank one, after a first file of the same kind. Risk: every
    // unfinished draft told it clashes with the other drafts, so that the
    // warning means nothing when two real stations do.
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Save_FilesWithNoName_DoNotClashWithEachOther(string? name)
    {
        await SaveAsync("first", TestStation.Config() with { Name = name });

        EditOutcome outcome = await SaveAsync("second", TestStation.Config() with { Name = name });

        Assert.DoesNotContain(outcome.Errors, error => error.Code == StationCodes.StationNameClash);
    }

    // Applying a valid saved station starts it in the engine, and the list
    // then shows it online and not different from its file. Otherwise the
    // person could not tell what runs.
    [Fact]
    public async Task Apply_RunsTheStationAndMarksItOnline()
    {
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.NotNull(_supervisor.Find("Linea1"));
        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.Equal(("Linea1", false as bool?), (summary.Online, summary.Differs));
    }

    // Applying names the text that was looked at, by its stamp: a file saved
    // again since is refused, and so is a request that names none, and
    // nothing runs or is logged as applied; the stamp of the file as it is
    // now puts it online. Risk: a change nobody at the line has seen going
    // onto the plant, under the name of whoever applied.
    [Fact]
    public async Task Apply_OfAFileSavedAgainSinceItWasLookedAt_IsRefused()
    {
        EditOutcome looked = await SaveAsync("line1", TestStation.Config());
        EditOutcome since = await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.5.41"));

        EditOutcome stale = await _editor.ApplyAsync("line1", looked.Stamp, By, Because, Ct);
        EditOutcome unnamed = await _editor.ApplyAsync("line1", " ", By, Because, Ct);

        Assert.Equal((EditStatus.Conflict, StationErrorCodes.ComparedMeanwhile), (stale.Status, Assert.Single(stale.Errors).Code));
        Assert.Equal((EditStatus.Rejected, StationErrorCodes.StampRequired), (unnamed.Status, Assert.Single(unnamed.Errors).Code));
        Assert.Null(_supervisor.Find("Linea1"));
        Assert.Empty(await _audit.FindAsync(new AuditQuery(Action: AuditAction.StationApplied), Ct));
        Assert.Equal(EditStatus.Done, (await _editor.ApplyAsync("line1", since.Stamp, By, Because, Ct)).Status);
    }

    // Applying a station makes known to the logs' aliases the names it
    // carries and those of the connection it runs with, so a log hides them
    // wherever they appear; tried with the station's name and the server of
    // a credential the page never saved. A database driver's first error
    // would otherwise carry the server and the login into the journal.
    [Fact]
    public async Task Apply_MakesTheStationsAndItsConnectionsNamesKnownToTheAliases()
    {
        string data = Directory.CreateDirectory(Path.Combine(_directory, "data")).FullName;
        DataSeal seal = TestSeal.In(_directory);
        Assert.True(_aliases.Begin(seal, LogAliases.SealedIn(data, seal)));
        await SaveAsync("line1", TestStation.Config());

        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal($"{_aliases.AliasOf("Linea1")} on {_aliases.AliasOf("server")}", _aliases.Hide("Linea1 on server"));
    }

    // Saving after applying is the offline side moving ahead of the online
    // one, and the comparison says exactly where.
    [Fact]
    public async Task SaveAfterApply_ShowsTheDifferenceUntilApplied()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.5"));

        Assert.True(Assert.Single(await _overview.ListAsync(Ct)).Differs);
        StationComparison comparison = (await _overview.CompareAsync("line1", Ct))!;
        Assert.Equal(TestStation.HostPath, Assert.Single(comparison.Differences).Path);

        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        Assert.False(Assert.Single(await _overview.ListAsync(Ct)).Differs);
    }

    // A station with errors is never applied: the outcome is invalid and
    // nothing runs. An invalid station must not reach the engine.
    [Fact]
    public async Task Apply_StationWithErrors_IsRefusedAndNothingRuns()
    {
        await SaveAsync("line1", TestStation.Config().ReachedAt(""));

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.Empty(_supervisor.Stations);
    }

    // A station whose block names a parameter differently from what the
    // database declares is not applied: the outcome is invalid with the
    // error under the parameter's path, nothing runs and nothing is
    // recorded as applied. Tried with dbo.Echo declaring @In as bigint
    // while the block passes an int; applying it would fail every run.
    [Fact]
    public async Task Apply_SignatureThatDiffers_IsRefusedAndNothingRuns()
    {
        ProcedureParameter bigint = TestStation.Parameter("In", "real", output: false);
        using StationEditor editor = EditorReading(new StandInReader(new SignatureFound([bigint])));
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.Equal("Transactions[0].Steps[1].Execute.Inputs[0].Type", Assert.Single(outcome.Errors).Path);
        Assert.Empty(_supervisor.Stations);
        Assert.DoesNotContain(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationApplied);
    }

    // A database that cannot be reached does not stop a station: it is
    // applied, the outcome warns, and the log's entry names the provider and
    // the procedures that went online unchecked. Without that entry, a run
    // failing later could not be traced to a check that never happened.
    [Fact]
    public async Task Apply_DatabaseUnreachable_AppliesAndRecordsTheUncheckedProcedures()
    {
        using StationEditor editor = EditorReading(new StandInReader(new SignatureUnreachable("Connection refused.")));
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.Equal("Transactions[0].Steps[1].Execute.ProcedureName", Assert.Single(outcome.Warnings).Path);
        Assert.NotNull(_supervisor.Find("Linea1"));
        AuditEntry applied = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationApplied);
        Assert.Equal($"\"Linea1\"; version 1; not checked against {TestCatalog.Provider.Title}, which did not answer: \"{TestStation.Procedure}\"", applied.Detail);
    }

    // A provider that cannot tell a procedure's parameters does not stop a
    // station either: it is applied without a warning, and the log's entry
    // says the provider offers no signatures and names the procedures that
    // went online unchecked. Risk: a station on such a provider refused, or
    // its procedures recorded as checked, or as a database that did not
    // answer.
    [Fact]
    public async Task Apply_ProviderOffersNoSignatures_AppliesAndRecordsTheUncheckedProcedures()
    {
        using StationEditor editor = EditorReading(null);
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.Empty(outcome.Warnings);
        AuditEntry applied = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationApplied);
        Assert.Equal($"\"Linea1\"; version 1; not checked, {TestCatalog.Provider.Title} offers no signatures: \"{TestStation.Procedure}\"", applied.Detail);
    }

    // A station refused for one error of a signature still carries the
    // warnings of the same check: the outcome lists both, the error as the
    // refusal and the warning beside it. Tried with two procedures, one whose
    // declared type differs (an error) and one the database cannot be asked
    // about (a warning). Risk: a person mending the error never learning
    // that another procedure went unchecked, until it fails in the plant.
    [Fact]
    public async Task Apply_RefusedForASignature_StillCarriesTheWarnings()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        StepConfig other = new(Execute: new ExecuteStepConfig("dbo.Other", [new ProcedureInputConfig("In", "whole", "In")], []));
        Dictionary<string, SignatureLookup?> answers = new()
        {
            [TestStation.Procedure] = new SignatureFound([TestStation.Parameter("In", "real", output: false)]),
            ["dbo.Other"] = new SignatureUnreachable("Connection refused.")
        };
        using StationEditor editor = EditorReading(new StandInReader(answers));
        await SaveAsync("line1", config with { Transactions = [transaction with { Steps = [.. transaction.Steps!, other] }] });

        EditOutcome outcome = await editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.Equal("Transactions[0].Steps[1].Execute.Inputs[0].Type", Assert.Single(outcome.Errors).Path);
        Assert.Equal("Transactions[0].Steps[2].Execute.ProcedureName", Assert.Single(outcome.Warnings).Path);
        Assert.Empty(_supervisor.Stations);
    }

    // A station whose credential is not set is not applied, and the refusal
    // says where to set it, as the resolver describes it. A refusal without it
    // would leave whoever applies guessing what is missing.
    [Fact]
    public async Task Apply_CredentialNotSet_SaysWhereToSetIt()
    {
        await SaveAsync("line1", TestStation.Config().UsingCredential("Nowhere"));

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.Contains("DataRelay credentials set Nowhere", Assert.Single(outcome.Errors).Message, StringComparison.Ordinal);
    }

    // A station whose credential was set for another provider than its
    // database's is not applied, nor started, and the refusal names both
    // providers at the field naming the credential. Procedures sent with a
    // connection string of another kind of database would fail at every run.
    [Fact]
    public async Task Apply_CredentialOfAnotherProvider_IsRefused()
    {
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        using var editor = new StationEditor(
            TestStationFolder.In(_directory),
            TestStationFolder.OnlineIn(_directory),
            TestStationFolder.VersionsIn(_directory),
            online,
            TestStationFolder.FourEyesIn(_directory),
            TestStationFolder.ApprovalsIn(_directory, online),
            _supervisor,
            new OneSecret(TestStation.Credential, "Other"),
            new SignatureCheck(),
            _audit,
            Matching,
            new LogAliases());
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        ConfigurationError error = Assert.Single(outcome.Errors);
        Assert.Equal((SecretCodes.SecretOtherProvider, DatabaseLink.CredentialPath), (error.Code, error.Path));
        Assert.Null(_supervisor.Find("Linea1"));
    }

    // Renaming a station and applying it must not leave the old name running
    // beside the new one, both driving the same PLC.
    [Fact]
    public async Task Apply_RenamedStation_ReplacesTheOldName()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config("Linea1Bis"));

        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(["Linea1Bis"], _supervisor.Stations.Select(station => station.Name));
    }

    // Deleting a file does not stop what runs from it, as deleting a block
    // offline leaves the PLC alone; the station stays in the list until
    // somebody takes it offline.
    [Fact]
    public async Task Delete_LeavesTheStationRunningUntilTakenOffline()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        await _editor.DeleteAsync("line1", By, Because, Ct);

        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.False(summary.OnDisk);
        Assert.NotNull(_supervisor.Find("Linea1"));

        Assert.Equal(EditStatus.Done, (await _editor.TakeOfflineAsync("Linea1", By, Because, Ct)).Status);
        Assert.Empty(await _overview.ListAsync(Ct));
        Assert.Empty(_supervisor.Stations);
    }

    // Two files cannot run the same station: applying a file whose station
    // name is already running from another file is a conflict, and the
    // running one stays as it is.
    [Fact]
    public async Task Apply_ANameRunningFromAnotherFile_IsAConflict()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await _editor.DeleteAsync("line1", By, Because, Ct);
        await SaveAsync("copy", TestStation.Config());

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "copy", By, Because, Ct);

        Assert.Equal(EditStatus.Conflict, outcome.Status);
    }

    // Changing what runs on the plant has to say why, in at most a thousand
    // characters: a year later the reason is all an auditor has. Without one,
    // or with blanks only, nothing is applied.
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Apply_WithoutAReason_IsRefusedAndNothingRuns(string? reason)
    {
        await SaveAsync("line1", TestStation.Config());

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "line1", By, reason, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.Equal("Reason", Assert.Single(outcome.Errors).Path);
        Assert.Empty(_supervisor.Stations);
    }

    // The same rule at its other end: a reason one character past the limit
    // is refused and nothing runs, one exactly at it is taken.
    [Fact]
    public async Task Apply_WithAReasonPastTheLimit_IsRefused_AndOneAtTheLimitIsTaken()
    {
        await SaveAsync("line1", TestStation.Config());

        EditOutcome tooLong = await _editor.ApplySavedAsync(_directory, "line1", By, new string('x', ChangeReason.MaxLength + 1), Ct);
        Assert.Equal(EditStatus.Rejected, tooLong.Status);
        Assert.Empty(_supervisor.Stations);

        EditOutcome atTheLimit = await _editor.ApplySavedAsync(_directory, "line1", By, new string('x', ChangeReason.MaxLength), Ct);
        Assert.Equal(EditStatus.Done, atTheLimit.Status);
    }

    // Taking a station off the plant needs a reason too; without one, the
    // station keeps running untouched.
    [Fact]
    public async Task TakeOffline_WithoutAReason_LeavesTheStationRunning()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        EditOutcome outcome = await _editor.TakeOfflineAsync("Linea1", By, reason: null, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.NotNull(_supervisor.Find("Linea1"));
    }

    // Deleting a station's file needs a reason too, since the file is gone
    // for good; without one, or with blanks only, the file stays and the
    // audit log gets nothing.
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Delete_WithoutAReason_LeavesTheFile(string? reason)
    {
        await SaveAsync("line1", TestStation.Config());
        int logged = LoggedLines();

        EditOutcome outcome = await _editor.DeleteAsync("line1", By, reason, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.Equal("Reason", Assert.Single(outcome.Errors).Path);
        Assert.True(File.Exists(Path.Combine(_directory, "line1.sealed")));
        Assert.Equal(logged, (await _audit.FindAsync(new AuditQuery(), Ct)).Count);
    }

    // What an auditor needs from each change: who, why, and field by field
    // what it did to the station that runs, with the number of the version
    // applying made; a new station's transactions each by name, as one added
    // later is.
    [Fact]
    public async Task EveryChange_IsRecordedWithWhoWhyAndWhat()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config().ReachedAt("10.0.0.5"));
        await _editor.ApplySavedAsync(_directory, "line1", By, "  PLC moved to the new cabinet ", Ct);
        await _editor.TakeOfflineAsync("Linea1", By, "Line stopped for the summer", Ct);
        await _editor.DeleteAsync("line1", By, "Line dismantled", Ct);

        IReadOnlyList<AuditEntry> entries = [.. (await _audit.FindAsync(new AuditQuery(), Ct)).Reverse()];

        Assert.Equal(
            [
                AuditAction.StationSaved, AuditAction.StationApplied, AuditAction.StationSaved,
                AuditAction.StationApplied, AuditAction.StationTakenOffline, AuditAction.StationDeleted
            ],
            entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal(("line1", By), (entry.Target, entry.Actor)));

        AuditEntry reapplied = entries[3];
        Assert.Equal("PLC moved to the new cabinet", reapplied.Reason);
        Assert.Equal("\"Linea1\"; version 2", reapplied.Detail);
        Assert.Equal(
            new AuditChange(TestStation.HostPath, $"\"{TestProtocol.Completed("plc")}\"", $"\"{TestProtocol.Completed("10.0.0.5")}\""),
            Assert.Single(reapplied.Changes!));

        Assert.Equal("Line stopped for the summer", entries[4].Reason);
        Assert.Null(entries[0].Reason);
        Assert.Contains(new AuditChange("Controller", null, "\"Test\""), entries[0].Changes!);
        Assert.All(TestStation.Config().Transactions!, transaction => Assert.Single(entries[0].Changes!, change => change.Field == $"Transactions[\"{transaction!.Name}\"]"));
        Assert.Contains(entries[5].Changes!, change => change.Field == "Plc" && change.Before!.Contains("10.0.0.5", StringComparison.Ordinal) && change.After is null);
        Assert.Equal("Line dismantled", entries[5].Reason);
    }

    // Only changes that happen go into the audit log: an apply refused for a
    // broken file or for a missing reason leaves no entry.
    [Fact]
    public async Task ARefusedChange_IsNotRecorded()
    {
        await SaveAsync("line1", TestStation.Config().ReachedAt(""));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await _editor.ApplySavedAsync(_directory, "line1", By, reason: null, Ct);

        Assert.Equal(AuditAction.StationSaved, Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct)).Action);
    }

    // Fail-safe: a change the log cannot hold is not made at all, while what
    // already runs goes on running.
    [Fact]
    public async Task WhenTheLogCannotBeWritten_NothingChanges()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        string blocked = Path.Combine(_directory, "blocked");
        File.WriteAllText(blocked, "a file where the log's folder should be");
        using var audit = new AuditLog(blocked, TestSeal.In(_directory), TimeProvider.System);
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        online.Set(new OnlineStation("Linea1", "line1", StationConfigJson.Serialize(TestStation.Config())));
        using var editor = new StationEditor(TestStationFolder.In(_directory), TestStationFolder.OnlineIn(_directory), TestStationFolder.VersionsIn(_directory), online, TestStationFolder.FourEyesIn(_directory), TestStationFolder.ApprovalsIn(_directory, online), _supervisor, new OneSecret(TestStation.Credential), new SignatureCheck(), audit, Matching, new LogAliases());
        byte[] before = File.ReadAllBytes(Path.Combine(_directory, "line1.sealed"));
        using JsonDocument changed = JsonDocument.Parse(StationConfigJson.Serialize(TestStation.Config("Linea1Bis")));

        await Assert.ThrowsAsync<AuditUnavailableException>(() => editor.SaveAsync("line1", changed.RootElement, null, By, Ct));
        await Assert.ThrowsAsync<AuditUnavailableException>(() => editor.TakeOfflineAsync("Linea1", By, Because, Ct));
        await Assert.ThrowsAsync<AuditUnavailableException>(() => editor.DeleteAsync("line1", By, Because, Ct));

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_directory, "line1.sealed")));
        Assert.NotNull(_supervisor.Find("Linea1"));
        Assert.Equal(["Linea1"], AtTheNextStart());
    }

    // A start runs what ran before it: a station with the text it was applied
    // with, whatever was saved since, errors included, and one whose file was
    // deleted. One never applied, or taken offline, stays off. Risk: a restart
    // putting on the plant a change nobody applied, with no reason in the log,
    // or stopping a line because somebody left a draft half written.
    [Fact]
    public async Task ARestart_RunsWhatRanBefore_AndNothingElse()
    {
        foreach (string id in new[] { "draft", "edited", "broken", "deleted", "stopped" })
        {
            await SaveAsync(id, TestStation.Config(id));
        }

        foreach (string id in new[] { "edited", "broken", "deleted", "stopped" })
        {
            Assert.Equal(EditStatus.Done, (await _editor.ApplySavedAsync(_directory, id, By, Because, Ct)).Status);
        }

        string applied = (await _overview.GetAsync("edited", Ct))!.Online!;
        await SaveAsync("edited", TestStation.Config("edited").ReachedAt("10.0.0.2"));
        await SaveAsync("broken", TestStation.Config("broken") with { Plc = null });
        await _editor.DeleteAsync("deleted", By, Because, Ct);
        await _editor.TakeOfflineAsync("stopped", By, Because, Ct);

        StationSet next = StationSet.Load(_directory, TestStationFolder.SealOf(_directory), Matching);

        Assert.Empty(next.Errors);
        Assert.Equal(["broken", "deleted", "edited"], next.Stations.Select(station => station.Name));
        Assert.Equal(applied, next.Sources["edited"].Json);
    }

    // A station renamed and applied is kept for the next start under its new
    // name alone, or both would run, driving the same PLC.
    [Fact]
    public async Task ARestart_AfterARename_RunsTheNewNameAlone()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config("Linea1Bis"));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        Assert.Equal(["Linea1Bis"], AtTheNextStart());
    }

    // Applying a station whose text cannot be kept for the next start changes
    // nothing that runs, leaves no version behind, and the log says the change
    // failed. Risk: a full disk leaving on the plant something the next start
    // would not run, or among the versions one that never ran.
    [Fact]
    public async Task Apply_WhenItCannotBeKeptForTheNextStart_LeavesWhatRuns()
    {
        await SaveAsync("line1", TestStation.Config());
        await File.WriteAllTextAsync(StationFile.OnlineIn(_directory), "a file where the folder should be", Ct);

        await Assert.ThrowsAnyAsync<IOException>(() => _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct));

        Assert.Empty(_supervisor.Stations);
        Assert.Null(Assert.Single(await _overview.ListAsync(Ct)).Online);
        Assert.Empty(TestStationFolder.VersionsIn(_directory).AllOf("line1"));
        Assert.Contains(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.ChangeFailed);
    }

    // A station is stopped even when its file for the next start will not go,
    // and stays listed as online, so whoever stopped it can ask again. Only on
    // Windows does a file somebody holds open refuse to be deleted. Risk: a
    // line that cannot be stopped because of a disk, or one that comes back at
    // a restart with nobody told.
    [Fact]
    public async Task TakeOffline_WhenItsFileWillNotGo_StopsItAndCanBeAskedAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere an open file can be deleted.");
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        await using (File.Open(Path.Combine(StationFile.OnlineIn(_directory), "line1.sealed"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => _editor.TakeOfflineAsync("Linea1", By, Because, Ct));
        }

        Assert.Empty(_supervisor.Stations);
        Assert.Equal("Linea1", Assert.Single(await _overview.ListAsync(Ct)).Online);

        Assert.Equal(EditStatus.Done, (await _editor.TakeOfflineAsync("Linea1", By, Because, Ct)).Status);
        Assert.Empty(AtTheNextStart());
    }

    // A station applied once that could not start, its credential missing say,
    // does not run, so nobody can take it offline: deleting it takes away what
    // the next start would run too, even with its file already gone, and the
    // log says so. Risk: a deleted station coming back at a later start.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_AStationThatCouldNotStart_KeepsItFromComingBack(bool onDisk)
    {
        TestStationFolder.OnlineIn(_directory).Keep("line1", "Linea1", StationConfigJson.Serialize(TestStation.Config()));
        if (onDisk)
        {
            await SaveAsync("line1", TestStation.Config());
        }

        Assert.Equal(EditStatus.Done, (await _editor.DeleteAsync("line1", By, Because, Ct)).Status);

        Assert.Empty(AtTheNextStart());
        AuditEntry deleted = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationDeleted);
        Assert.Contains("next start", deleted.Detail, StringComparison.Ordinal);
        Assert.NotEmpty(deleted.Changes!);
    }

    // A station applied under the name of one kept for the next start without
    // running takes its place. Two of one name would both stay out at the next
    // start, and the line that ran would stop.
    [Fact]
    public async Task Apply_TheNameOfAStationThatCouldNotStart_TakesItsPlace()
    {
        TestStationFolder.OnlineIn(_directory).Keep("old", "linea1", StationConfigJson.Serialize(TestStation.Config("linea1")));
        await SaveAsync("line1", TestStation.Config());

        Assert.Equal(EditStatus.Done, (await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct)).Status);

        Assert.Equal(["Linea1"], AtTheNextStart());
    }

    // One station more than a start takes is refused, while one already online
    // is still applied: past that number the next start would run none at all.
    [Fact]
    public async Task Apply_OneMoreThanAStartTakes_IsRefused()
    {
        SealedFolder online = StationFile.OnlineSealedIn(_directory, TestStationFolder.SealOf(_directory));
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        foreach (int i in Enumerable.Range(1, StationSet.MaxStations - 1))
        {
            online.Write($"other{i}", "{}"u8.ToArray());
        }

        await SaveAsync("line2", TestStation.Config("Linea2"));

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "line2", By, Because, Ct);

        Assert.Equal((EditStatus.Conflict, StationCodes.StationSetTooMany), (outcome.Status, Assert.Single(outcome.Errors).Code));
        Assert.Null(_supervisor.Find("Linea2"));
        Assert.Equal(EditStatus.Done, (await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct)).Status);
    }

    // A station is saved up to a size, measured both as it is sent and as its
    // file would hold it, and refused past it with nothing written, saying
    // which limit. A larger file already there is still listed and still
    // applied, so an update stops no plant. Risk: an account that may edit
    // saves files so large that every look at the stations, and every start,
    // takes more memory than the computer has.
    [Fact]
    public async Task Save_AStationPastTheLargestSize_IsRefused_AndOneAlreadyThereStillRuns()
    {
        // As it is saved, its address completed, so what is sent is as long.
        await SaveAsync("other", TestStation.Config("Other"));
        StationConfig saved = StationConfigJson.Deserialize((await TestStationFolder.In(_directory).ReadAsync("other", Ct))!)! with { Name = "Linea1" };

        StationConfig Sized(int bytes)
        {
            StationConfig Named(string name) => saved with { Transactions = [saved.Transactions![0]! with { Name = name }] };
            return Named(new string('n', bytes - Encoding.UTF8.GetByteCount(StationConfigJson.Serialize(Named(string.Empty)))));
        }

        async Task<EditOutcome> SendAsync(string id, string json)
        {
            using JsonDocument body = JsonDocument.Parse(json);
            return await _editor.SaveAsync(id, body.RootElement, null, By, Ct);
        }

        // Short as it is sent, and past the limit once indented in its file.
        string spreading = $$"""{"transactions":[{{string.Join(',', Enumerable.Repeat("{}", StationEditor.MaxStationBytes / 8))}}]}""";
        string larger = StationConfigJson.Serialize(Sized(StationEditor.MaxStationBytes + 1));
        foreach (string json in new[] { larger, spreading })
        {
            EditOutcome refused = await SendAsync("line1", json);
            Assert.Equal((EditStatus.Rejected, StationErrorCodes.TooLarge), (refused.Status, Assert.Single(refused.Errors).Code));
            Assert.False(TestStationFolder.In(_directory).Holds("line1"));
        }

        Assert.Equal(EditStatus.Done, (await SendAsync("line1", StationConfigJson.Serialize(Sized(StationEditor.MaxStationBytes)))).Status);

        await TestStationFolder.In(_directory).WriteAsync("line1", larger, Ct);
        Assert.Contains(await _overview.ListAsync(Ct), station => station.Id == "line1");
        Assert.Equal(EditStatus.Done, (await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct)).Status);
        Assert.Equal(["Linea1"], AtTheNextStart());
    }

    // As many stations are saved as run at once: one more, created or saved
    // under a new file, is refused with nothing written, while one already
    // there is saved again as before. Risk: an account that may edit fills
    // the folder with files, all read at every look at the stations, until
    // the computer has no memory left for the plant.
    [Fact]
    public async Task Save_OneMoreThanRun_IsRefused_AndOneAlreadyThereIsSaved()
    {
        foreach (int i in Enumerable.Range(1, StationSet.MaxStations))
        {
            await TestStationFolder.In(_directory).WriteAsync($"line{i}", "{}", Ct);
        }

        EditOutcome created = await _editor.CreateAsync("One more", null, TestStation.Controller, null, By, Ct);
        EditOutcome saved = await SaveAsync("another", TestStation.Config());

        Assert.All([created, saved], refused => Assert.Equal((EditStatus.Conflict, StationErrorCodes.TooManySaved), (refused.Status, Assert.Single(refused.Errors).Code)));
        Assert.Equal(StationSet.MaxStations, TestStationFolder.In(_directory).Ids().Count);
        Assert.Equal(EditStatus.Done, (await SaveAsync("line1", TestStation.Config())).Status);
    }

    // A new station is a draft with its name, its kind of controller and its PLC
    // address as its protocol completes what was typed, under a file name the
    // editor chose, with what is still missing listed as problems.
    [Fact]
    public async Task Create_WritesADraftUnderAFileNameOfItsOwn()
    {
        EditOutcome outcome = await _editor.CreateAsync("  Pressa già 3 ", "10.0.5.40", TestStation.Controller, null, By, Ct);

        Assert.Equal((EditStatus.Done, "pressa-gia-3"), (outcome.Status, outcome.Id));
        Assert.Contains(outcome.Errors, error => error.Path == DatabaseLink.CredentialPath);
        Assert.DoesNotContain(outcome.Errors, error => error.Path == "Controller");
        StationSummary summary = Assert.Single(await _overview.ListAsync(Ct));
        Assert.Equal(("pressa-gia-3", "Pressa già 3", TestProtocol.Completed("10.0.5.40"), 0), (summary.Id, summary.Name, summary.Endpoint, summary.Transactions));
        Assert.Null(summary.Online);

        AuditEntry entry = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct));
        Assert.Equal((AuditAction.StationSaved, "pressa-gia-3"), (entry.Action, entry.Target));
    }

    // A new station past the largest size, as its file writes it, is refused
    // like a saved one, with nothing written and no entry: tried with a name of
    // apostrophes, each written as six characters. Risk: whoever may edit
    // filling the folder with files that take the memory from the plant, and
    // the audit log with their text.
    [Fact]
    public async Task Create_AStationPastTheLargestSize_IsRefused()
    {
        EditOutcome refused = await _editor.CreateAsync(new string('\'', (StationEditor.MaxStationBytes / 6) + 1), null, TestStation.Controller, null, By, Ct);

        Assert.Equal((EditStatus.Rejected, StationErrorCodes.TooLarge), (refused.Status, Assert.Single(refused.Errors).Code));
        Assert.Empty(TestStationFolder.In(_directory).Ids());
        Assert.Empty(await _audit.FindAsync(new AuditQuery(), Ct));
    }

    // A station created without saying its kind of controller is still written,
    // as any draft is, and the missing kind is listed among its problems. Risk: a
    // draft that looks complete and then addresses its tags the wrong way.
    [Fact]
    public async Task Create_WithoutAController_ListsItAsAProblem()
    {
        EditOutcome outcome = await _editor.CreateAsync("Senza tipo", "10.0.5.41", null, null, By, Ct);

        Assert.Equal(EditStatus.Done, outcome.Status);
        Assert.Contains(outcome.Errors, error => error.Path == "Controller");
    }

    // Never over an existing station, whatever the names look like.
    [Fact]
    public async Task Create_ANameInUse_IsRefused_AndAFileNameInUse_IsSteppedAround()
    {
        await SaveAsync("linea1", TestStation.Config("Linea1"));

        EditOutcome sameName = await _editor.CreateAsync("linea1", null, TestStation.Controller, null, By, Ct);
        EditOutcome sameFile = await _editor.CreateAsync("Linea-1", null, TestStation.Controller, null, By, Ct);

        Assert.Equal(EditStatus.Conflict, sameName.Status);
        Assert.Equal((EditStatus.Done, "linea-1"), (sameFile.Status, sameFile.Id));
        StationDetail untouched = (await _overview.GetAsync("linea1", Ct))!;
        Assert.Equal("Linea1", StationConfigJson.Deserialize(untouched.Offline!)!.Name);
    }

    // A new station needs a name that is not blank; otherwise it is rejected
    // and nothing is created. A nameless file could not be told from the
    // others.
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Create_WithoutAName_IsRefused(string? name)
    {
        EditOutcome outcome = await _editor.CreateAsync(name, "10.0.5.40", TestStation.Controller, null, By, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.Empty(await _overview.ListAsync(Ct));
    }

    // A station that will not open stops only itself: tried with a file altered by
    // one byte beside a sound one. It stays in the list and on its page with the
    // reason; it cannot be applied, and cannot be saved over, since what it held
    // may yet open again and the log could not show what changed; it can be
    // deleted, with the log saying its content was not known. The sound one goes
    // on as ever. A file that vanished from the list, or that took the others down,
    // would hide a fault or spread it.
    [Fact]
    public async Task AStationThatWillNotOpen_StopsOnlyItself()
    {
        await SaveAsync("good", TestStation.Config());
        await SaveAsync("line1", TestStation.Config() with { Name = "Other" });
        string file = Path.Combine(_directory, "line1.sealed");
        byte[] content = await File.ReadAllBytesAsync(file, Ct);
        content[^1] ^= 1;
        await File.WriteAllBytesAsync(file, content, Ct);

        IReadOnlyList<StationSummary> list = await _overview.ListAsync(Ct);
        Assert.Contains(list.Single(station => station.Id == "line1").Errors, error => error.Code == StationCodes.FileUnreadable);
        Assert.Empty(list.Single(station => station.Id == "good").Errors);
        StationDetail? detail = await _overview.GetAsync("line1", Ct);
        Assert.Null(detail!.Offline);
        Assert.Contains(detail.Errors, error => error.Code == StationCodes.FileUnreadable);

        EditOutcome applied = await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        Assert.Equal(EditStatus.Invalid, applied.Status);
        Assert.Contains(applied.Errors, error => error.Code == StationCodes.FileUnreadable);

        EditOutcome saved = await SaveAsync("line1", TestStation.Config() with { Name = "Other" });
        Assert.Equal(EditStatus.Invalid, saved.Status);
        Assert.Equal(content, await File.ReadAllBytesAsync(file, Ct));

        Assert.Equal(EditStatus.Done, (await _editor.DeleteAsync("line1", By, Because, Ct)).Status);
        Assert.False(File.Exists(file));
        AuditEntry deleted = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationDeleted);
        Assert.Contains("not known", deleted.Detail, StringComparison.Ordinal);
    }

    // Without a key that works a save and a creation are refused with a code the
    // page translates, and neither a file nor a line in the log appears: tried with
    // a key that will not open. A change the log records but the disk never got
    // would have the log lie.
    [Fact]
    public async Task WithoutAWorkingKey_NothingIsSaved()
    {
        await SaveAsync("line1", TestStation.Config());
        await File.WriteAllBytesAsync(Path.Combine(_directory, "secrets", "data.key"), [1, 2, 3], Ct);
        int logged = LoggedLines();

        EditOutcome saved = await SaveAsync("line2", TestStation.Config() with { Name = "Other" });
        EditOutcome created = await _editor.CreateAsync("Third", "plc", TestStation.Controller, null, By, Ct);

        Assert.Equal(EditStatus.Conflict, saved.Status);
        Assert.Equal(StationErrorCodes.CannotSeal, Assert.Single(saved.Errors).Code);
        Assert.Equal(EditStatus.Conflict, created.Status);
        Assert.False(File.Exists(Path.Combine(_directory, "line2.sealed")));
        Assert.Equal(logged, LoggedLines());
    }

    // An id that is not a safe file name is refused for that, with its own
    // code, before anything else is looked at: before the reason is asked for
    // when applying or deleting, tried with none and with one, and before
    // whether the key opens when saving. Said in another order, a request
    // with several faults would tell the person about the one that is not the
    // cause, and a crafted id would be looked up as a file.
    [Theory]
    [InlineData(null)]
    [InlineData(Because)]
    public async Task AnUnsafeId_IsRefusedAsSuch_BeforeAnythingElse(string? reason)
    {
        EditOutcome applied = await _editor.ApplySavedAsync(_directory, "../escape", By, reason, Ct);
        EditOutcome deleted = await _editor.DeleteAsync("../escape", By, reason, Ct);

        Assert.Equal(StationErrorCodes.IdInvalid, Assert.Single(applied.Errors).Code);
        Assert.Equal(StationErrorCodes.IdInvalid, Assert.Single(deleted.Errors).Code);
        Assert.Equal((EditStatus.Rejected, EditStatus.Rejected), (applied.Status, deleted.Status));
    }

    // Saving under an id that is not a safe file name is refused for that
    // even when the key will not open: the id is the fault the person can mend.
    [Fact]
    public async Task AnUnsafeId_IsRefusedAsSuch_EvenWithoutAWorkingKey()
    {
        await SaveAsync("line1", TestStation.Config());
        await File.WriteAllBytesAsync(Path.Combine(_directory, "secrets", "data.key"), [1, 2, 3], Ct);

        EditOutcome saved = await SaveAsync("../escape", TestStation.Config());

        Assert.Equal(StationErrorCodes.IdInvalid, Assert.Single(saved.Errors).Code);
    }

    // A file that is not there is told so, not called unreadable, whether it
    // is applied or deleted: NotFound with the code naming the file. A
    // station that cannot be read is another case, which keeps the person
    // from deleting a file that is in its place.
    [Fact]
    public async Task ApplyingOrDeleting_AFileThatIsNotThere_SaysItIsNotThere()
    {
        EditOutcome applied = await _editor.ApplySavedAsync(_directory, "absent", By, Because, Ct);
        EditOutcome deleted = await _editor.DeleteAsync("absent", By, Because, Ct);

        Assert.Equal((EditStatus.NotFound, EditStatus.NotFound), (applied.Status, deleted.Status));
        Assert.Equal(StationErrorCodes.NoFile, Assert.Single(applied.Errors).Code);
        Assert.Equal(StationErrorCodes.NoFile, Assert.Single(deleted.Errors).Code);
    }

    // The log notes that a deleted station's content was not known only when
    // it could not be read; a station that was whole is recorded with what it
    // held and no note. A note on every deletion would say, of every station
    // the log has lost, that its content was never kept.
    [Fact]
    public async Task DeletingAReadableStation_RecordsNoNoteOfUnknownContent()
    {
        await SaveAsync("line1", TestStation.Config());

        await _editor.DeleteAsync("line1", By, Because, Ct);

        AuditEntry deleted = Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.StationDeleted);
        Assert.Null(deleted.Detail);
    }

    // A station whose name another file uses, which parses without a fault, is
    // not applied: its errors are the name's alone and nothing runs. Two
    // stations of one name could not both run, and the one that came second
    // would take the first's place without anybody asking.
    [Fact]
    public async Task Apply_ANameAnotherFileUses_IsRefusedAndNothingRuns()
    {
        await SaveAsync("line1", TestStation.Config());
        await SaveAsync("copy", TestStation.Config());

        EditOutcome outcome = await _editor.ApplySavedAsync(_directory, "copy", By, Because, Ct);

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.Contains(outcome.Errors, error => error.Path == "Name" && error.Message.Contains("line1.sealed", StringComparison.Ordinal));
        Assert.Empty(_supervisor.Stations);
    }

    // Applying a station under a new name takes the old name off the list of
    // what runs: afterwards the old name is not running, so taking it offline
    // is told NotFound. An old name left in the list would be offered for
    // taking offline and answered as done for a station that is gone.
    [Fact]
    public async Task Apply_RenamedStation_LeavesTheOldNameNotRunning()
    {
        await SaveAsync("line1", TestStation.Config());
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);
        await SaveAsync("line1", TestStation.Config("Linea1Bis"));
        await _editor.ApplySavedAsync(_directory, "line1", By, Because, Ct);

        EditOutcome old = await _editor.TakeOfflineAsync("Linea1", By, Because, Ct);

        Assert.Equal(EditStatus.NotFound, old.Status);
        Assert.Equal(StationErrorCodes.NotRunning, Assert.Single(old.Errors).Code);
        Assert.Equal(EditStatus.Done, (await _editor.TakeOfflineAsync("Linea1Bis", By, Because, Ct)).Status);
    }

    // A body that fails inside one of its fields is rejected with the path of
    // that field, not the document's: the page shows the fault beside it.
    [Fact]
    public async Task Save_ABodyThatFailsWithinAField_NamesTheField()
    {
        using JsonDocument body = JsonDocument.Parse("""{ "name": { "x": 1 } }""");

        EditOutcome outcome = await _editor.SaveAsync("line1", body.RootElement, null, By, Ct);

        Assert.Equal(EditStatus.Rejected, outcome.Status);
        Assert.StartsWith("$.", Assert.Single(outcome.Errors).Path, StringComparison.Ordinal);
    }

    // A new station's PLC section is the one of the first protocol that
    // speaks to the controller given, not simply the first protocol listed:
    // tried with two protocols, the first with no bridge to the controller
    // and the second with one. Risk: a draft whose address sits where its
    // controller's tags cannot be carried.
    [Fact]
    public async Task Create_PutsThePlcInTheSectionOfTheProtocolThatSpeaksToTheController()
    {
        var catalog = new PieceCatalog(
            [TestController.Instance],
            [new TestProtocol("other"), new TestProtocol(TestCatalog.Section)],
            [new TestBridge(TestCatalog.Section, TestController.Instance.Name)],
            TestCatalog.Instance.Providers,
            [],
            []);
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        using var editor = new StationEditor(
            TestStationFolder.In(_directory),
            TestStationFolder.OnlineIn(_directory),
            TestStationFolder.VersionsIn(_directory),
            online,
            TestStationFolder.FourEyesIn(_directory),
            TestStationFolder.ApprovalsIn(_directory, online),
            _supervisor,
            new OneSecret(TestStation.Credential),
            new SignatureCheck(),
            _audit,
            catalog,
            new LogAliases());

        EditOutcome outcome = await editor.CreateAsync("Due", "10.0.5.40", TestStation.Controller, null, By, Ct);

        StationDetail detail = (await _overview.GetAsync(outcome.Id!, Ct))!;
        Assert.Equal([TestCatalog.Section], StationConfigJson.Deserialize(detail.Offline!)!.Plc!.Keys);
    }

    // The stations a start would run now.
    private IEnumerable<string> AtTheNextStart() =>
        StationSet.Load(_directory, TestStationFolder.SealOf(_directory), Matching).Stations.Select(station => station.Name);

    // The log is counted in its files, as it cannot be opened without the key.
    private int LoggedLines() =>
        Directory.GetFiles(Path.Combine(_directory, "audit"), "audit-*.sealed").Sum(file => File.ReadAllLines(file).Length);

    public async ValueTask DisposeAsync()
    {
        _editor.Dispose();
        _audit.Dispose();
        await _supervisor.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    private StationEditor EditorReading(IProcedureSignatureReader? reader)
    {
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        return new StationEditor(
            TestStationFolder.In(_directory),
            TestStationFolder.OnlineIn(_directory),
            TestStationFolder.VersionsIn(_directory),
            online,
            TestStationFolder.FourEyesIn(_directory),
            TestStationFolder.ApprovalsIn(_directory, online),
            _supervisor,
            new OneSecret(TestStation.Credential),
            new SignatureCheck(),
            _audit,
            TestCatalog.With(signatures: reader),
            new LogAliases());
    }

    private async Task<EditOutcome> SaveAsync(string id, StationConfig config, string? stamp = null)
    {
        using JsonDocument body = JsonDocument.Parse(StationConfigJson.Serialize(config));
        return await _editor.SaveAsync(id, body.RootElement, stamp, By, Ct);
    }
}
