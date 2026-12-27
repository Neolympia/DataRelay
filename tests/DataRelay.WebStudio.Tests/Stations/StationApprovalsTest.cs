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

// Four eyes: a saved file goes online once a second person has approved it.
// The engine behind the editor is the real supervisor, with PLCs that never
// answer.
public sealed class StationApprovalsTest : IAsyncDisposable
{
    private const string Because = "Commissioning";

    private static readonly AuditActor Mario = new("Mario", AuditActor.Session, "10.0.0.7");
    private static readonly AuditActor Anna = new("Anna", AuditActor.Session, "10.0.0.8");
    private static readonly AuditActor Luca = new("Luca", AuditActor.Session, "10.0.0.9");

    private static readonly PieceCatalog Matching = TestCatalog.With(signatures: new StandInReader(new SignatureFound(TestStation.Signature)));

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-approvals-").FullName;
    private readonly StationSupervisor _supervisor;
    private readonly AuditLog _audit;
    private readonly StationFolder _folder;
    private readonly OnlineStations _online = new(new Dictionary<string, StationSource>());
    private readonly FourEyesSwitch _fourEyes;
    private readonly DraftApprovals _approvals;
    private readonly StationEditor _editor;
    private readonly StationOverview _overview;

    public StationApprovalsTest()
    {
        _supervisor = new StationSupervisor(new UnreachablePlc(), new NoDatabase(), new EngineState([]), NullLoggerFactory.Instance, new StationWaits { Backoff = TimeSpan.FromSeconds(10) });
        _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);
        _folder = TestStationFolder.In(_directory);
        _fourEyes = TestStationFolder.FourEyesIn(_directory);
        _approvals = TestStationFolder.ApprovalsIn(_directory, _online);
        _editor = Editor(_audit);
        _overview = new StationOverview(_folder, _online, _approvals, Matching);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string DraftFile => Path.Combine(DraftFolder.DirectoryIn(_directory), "line1.sealed");

    public async ValueTask DisposeAsync()
    {
        _editor.Dispose();
        _audit.Dispose();
        await _supervisor.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    // With four eyes on, a saved file is applied only once somebody else has
    // approved it, and applying stays an act of its own; the log's entry of
    // the approval says what it would change of what runs, and the entry of
    // applying and the version it makes name who approved. With them off,
    // nobody is asked. Risk: a change on the plant that one person alone put
    // there, or one nobody can tell who let through.
    [Fact]
    public async Task ASavedFile_GoesOnline_OnceASecondPersonApproved()
    {
        await SaveAsync(Mario, "10.0.0.1");
        Assert.Equal(EditStatus.Done, (await ApplyAsync()).Status);
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.2");

        EditOutcome alone = await ApplyAsync();
        string runs = _online.ById("line1")!.Json;
        EditOutcome approved = await ApproveAsync(Anna);
        string stillRuns = _online.ById("line1")!.Json;
        EditOutcome applied = await ApplyAsync();

        Assert.Equal((EditStatus.Conflict, StationErrorCodes.NotApproved), (alone.Status, Assert.Single(alone.Errors).Code));
        Assert.Equal(EditStatus.Done, approved.Status);
        Assert.Equal(runs, stillRuns);
        Assert.Equal(EditStatus.Done, applied.Status);
        Assert.Equal("Anna", TestStationFolder.VersionsIn(_directory).Open("line1", 2).Version!.Origin.ApprovedBy);
        IReadOnlyList<AuditEntry> log = await _audit.FindAsync(new AuditQuery(), Ct);
        Assert.Equal("\"Linea1\"; version 2; approved by Anna", log[0].Detail);
        Assert.Equal((AuditAction.StationApproved, "line1", "Anna"), (log[1].Action, log[1].Target, log[1].Actor.Name));
        Assert.Equal(TestStation.HostPath, Assert.Single(log[1].Changes!).Field);
    }

    // Nobody who saved the file since it was last applied approves it, first
    // or last to save, whatever the case their name is written in; once it is
    // applied, the count starts again. Risk: two people changing a station in
    // turn, and the first approving a text that is still partly their own.
    [Fact]
    public async Task WhoeverSavedSinceTheLastApply_CannotApprove()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        await SaveAsync(Anna, "10.0.0.2");

        foreach (AuditActor author in new[] { Mario, Anna, Mario with { Name = "MARIO" } })
        {
            Assert.Equal(StationErrorCodes.OwnChange, Assert.Single((await ApproveAsync(author)).Errors).Code);
        }

        Assert.Equal(EditStatus.Done, (await ApproveAsync(Luca)).Status);
        Assert.Equal(EditStatus.Done, (await ApplyAsync()).Status);
        await SaveAsync(Anna, "10.0.0.3");
        Assert.Equal(EditStatus.Done, (await ApproveAsync(Mario)).Status);
    }

    // The count starts again from what was last applied from the saved file,
    // also once somebody has gone back to an older version. Risk: two people
    // who both changed a station once left with nobody to approve the next
    // change.
    [Fact]
    public async Task AfterGoingBack_TheCountStartsFromTheFileAsItWasApplied()
    {
        await SaveAsync(Mario, "10.0.0.1");
        await ApplyAsync();
        await SaveAsync(Mario, "10.0.0.2");
        await ApplyAsync();
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await _editor.ApplyVersionAsync("line1", 1, Anna, Because, Ct);

        await SaveAsync(Anna, "10.0.0.3");

        Assert.Equal(["Anna"], (await _overview.GetAsync("line1", Ct))!.Approval!.SavedBy);
        Assert.Equal(EditStatus.Done, (await ApproveAsync(Mario)).Status);
    }

    // An approval is for one text: another saved over it is without one, and
    // the same saved again keeps it. Risk: a change slipped in after the
    // second person looked.
    [Fact]
    public async Task ALaterSave_MakesTheApprovalFall_AndTheSameTextKeepsIt()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        await ApproveAsync(Anna);

        await SaveAsync(Mario, "10.0.0.1");
        Assert.Equal("Anna", (await _overview.GetAsync("line1", Ct))!.Approval!.Given!.By);
        await SaveAsync(Mario, "10.0.0.2");

        Assert.Null((await _overview.GetAsync("line1", Ct))!.Approval!.Given);
        Assert.Equal(StationErrorCodes.NotApproved, Assert.Single((await ApplyAsync()).Errors).Code);
    }

    // An approval names the text that was looked at: without its stamp, or
    // with that of a file saved over since, it is refused and nothing is
    // recorded. Risk: somebody approving a change they never saw.
    [Fact]
    public async Task AnApproval_IsForTheTextThatWasLookedAt()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        string looked = (await _overview.CompareAsync("line1", Ct))!.Stamp!;
        await SaveAsync(Mario, "10.0.0.2");
        int logged = (await _audit.FindAsync(new AuditQuery(), Ct)).Count;

        EditOutcome unnamed = await _editor.ApproveAsync("line1", " ", Anna, Ct);
        EditOutcome old = await _editor.ApproveAsync("line1", looked, Anna, Ct);

        Assert.Equal((EditStatus.Rejected, StationErrorCodes.StampRequired), (unnamed.Status, Assert.Single(unnamed.Errors).Code));
        Assert.Equal((EditStatus.Conflict, StationErrorCodes.ComparedMeanwhile), (old.Status, Assert.Single(old.Errors).Code));
        Assert.Equal(logged, (await _audit.FindAsync(new AuditQuery(), Ct)).Count);
    }

    // Only a person's own session approves: a service's key, used on the API
    // or by an AI through MCP, is refused. Risk: an AI, or a script,
    // approving what another one proposed, with no person having looked.
    [Theory]
    [InlineData("key:0a1b")]
    [InlineData("mcp:0a1b")]
    public async Task AKey_CannotApprove(string via)
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");

        EditOutcome outcome = await ApproveAsync(Anna with { Via = via });

        Assert.Equal(StationErrorCodes.ApprovedByAPerson, Assert.Single(outcome.Errors).Code);
        Assert.Equal(StationErrorCodes.NotApproved, Assert.Single((await ApplyAsync()).Errors).Code);
    }

    // A text a service's key saved, on the API or through MCP, is approved by
    // nobody until a person saves it again, even unchanged, and that person
    // counts among its authors with whoever saved before the key; the key
    // saving it once more answers for nothing, and one that saves again a
    // text already approved leaves its approval. Risk: whoever holds a key
    // changing a station with it, then approving the change under their own
    // name.
    [Theory]
    [InlineData("key:0a1b")]
    [InlineData("mcp:0a1b")]
    public async Task WhatAKeySaved_IsApproved_OnlyOnceAPersonSavedItAgain(string via)
    {
        var robot = new AuditActor("Robot", via, "10.0.0.10");
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        await SaveAsync(robot, "10.0.0.2");
        await SaveAsync(robot, "10.0.0.2");

        Assert.True((await OnTheTileAsync())!.ByKey);
        Assert.Equal(StationErrorCodes.SavedByKey, Assert.Single((await ApproveAsync(Luca)).Errors).Code);

        await SaveAsync(Anna, "10.0.0.2");

        Assert.False((await OnTheTileAsync())!.ByKey);
        Assert.Equal(StationErrorCodes.OwnChange, Assert.Single((await ApproveAsync(Anna)).Errors).Code);
        Assert.Equal(StationErrorCodes.OwnChange, Assert.Single((await ApproveAsync(Mario)).Errors).Code);
        Assert.Equal(EditStatus.Done, (await ApproveAsync(Luca)).Status);
        await SaveAsync(robot, "10.0.0.2");
        Assert.Equal(EditStatus.Done, (await ApplyAsync()).Status);
    }

    // Who saved a file is kept with four eyes off too. Risk: whoever saved a
    // change just before they were turned on approving it alone.
    [Fact]
    public async Task WhoSavedBeforeFourEyesWereOn_IsKnown()
    {
        await SaveAsync(Mario, "10.0.0.1");
        await _editor.SetFourEyesAsync(true, Luca, Ct);

        Assert.Equal(StationErrorCodes.OwnChange, Assert.Single((await ApproveAsync(Mario)).Errors).Code);
        Assert.Equal(EditStatus.Done, (await ApproveAsync(Anna)).Status);
    }

    // What already ran needs nobody else: a version gone back to, the saved
    // file as it was last applied once the station was taken offline, and a
    // file saved back to what runs. Risk: a line standing still at night for
    // want of a second person.
    [Fact]
    public async Task WhatAlreadyRan_NeedsNoApproval()
    {
        await SaveAsync(Mario, "10.0.0.1");
        await ApplyAsync();
        await SaveAsync(Mario, "10.0.0.2");
        await ApplyAsync();
        await _editor.SetFourEyesAsync(true, Luca, Ct);

        await _editor.TakeOfflineAsync("Linea1", Mario, Because, Ct);
        Assert.Null((await _overview.GetAsync("line1", Ct))!.Approval);
        Assert.Equal(StationErrorCodes.NothingToApprove, Assert.Single((await ApproveAsync(Anna)).Errors).Code);
        Assert.Equal(EditStatus.Done, (await ApplyAsync()).Status);

        EditOutcome back = await _editor.ApplyVersionAsync("line1", 1, Mario, Because, Ct);
        Assert.Equal(EditStatus.Done, back.Status);
        Assert.Null(TestStationFolder.VersionsIn(_directory).Open("line1", back.Version!.Value).Version!.Origin.ApprovedBy);

        await SaveAsync(Mario, "10.0.0.3");
        await SaveAsync(Mario, "10.0.0.1");
        Assert.Equal(EditStatus.Done, (await ApplyAsync()).Status);
    }

    // A file nobody is known to have saved cannot be approved until somebody
    // saves it again, even unchanged: tried with the record of who did gone,
    // damaged, and of another text. Risk: whoever wrote the file approving
    // it because the record of it was lost.
    [Theory]
    [InlineData("gone")]
    [InlineData("damaged")]
    [InlineData("other text")]
    public async Task AFileNobodyIsKnownToHaveSaved_HasToBeSavedAgain(string how)
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        if (how == "gone")
        {
            File.Delete(DraftFile);
        }
        else if (how == "damaged")
        {
            await File.WriteAllBytesAsync(DraftFile, [1, 2, 3], Ct);
        }
        else
        {
            await _folder.WriteAsync("line1", StationConfigJson.Serialize(TestStation.Config().ReachedAt("10.0.0.9")), Ct);
        }

        Assert.Null((await _overview.GetAsync("line1", Ct))!.Approval!.SavedBy);
        Assert.Equal(StationErrorCodes.SavedByUnknown, Assert.Single((await ApproveAsync(Mario)).Errors).Code);

        using JsonDocument same = JsonDocument.Parse((await _folder.ReadAsync("line1", Ct))!);
        await _editor.SaveAsync("line1", same.RootElement, null, Anna, Ct);

        Assert.Equal(StationErrorCodes.OwnChange, Assert.Single((await ApproveAsync(Anna)).Errors).Code);
        Assert.Equal(EditStatus.Done, (await ApproveAsync(Luca)).Status);
    }

    // What is wrong with a file is said before that nobody approved it, since
    // mending it makes another text. Risk: a second person asked twice for
    // the same change.
    [Fact]
    public async Task AFilesOwnProblems_ComeBeforeItsApproval()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "");

        EditOutcome outcome = await ApplyAsync();

        Assert.Equal(EditStatus.Invalid, outcome.Status);
        Assert.DoesNotContain(outcome.Errors, error => error.Code == StationErrorCodes.NotApproved);
    }

    // The page is told of a file that waits, who saved it and who approved
    // it, on the station's tile as on its page; nothing with four eyes off,
    // and nothing for a file that is what runs. Risk: a person asked for an
    // approval nobody needs, or a change waiting with nobody told.
    [Fact]
    public async Task TheApproval_IsShownWhereOneIsNeeded()
    {
        await SaveAsync(Mario, "10.0.0.1");
        Assert.Null(await OnTheTileAsync());

        await _editor.SetFourEyesAsync(true, Luca, Ct);
        DraftApproval waiting = (await OnTheTileAsync())!;
        await ApproveAsync(Anna);
        DraftApproval given = (await OnTheTileAsync())!;
        await ApplyAsync();

        Assert.Equal(["Mario"], waiting.SavedBy);
        Assert.Null(waiting.Given);
        Assert.Equal("Anna", given.Given!.By);
        Assert.Null(await OnTheTileAsync());
    }

    // Four eyes turned on or off is an entry of its own, written before the
    // change and only when there is one; a file of theirs that will not open
    // leaves them on. Risk: the second person done away with and nothing
    // saying so, by a damaged file or by a log that would not write.
    [Fact]
    public async Task FourEyes_AreTurnedWithARecord_AndStayOnWhenDamaged()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await File.WriteAllBytesAsync(Path.Combine(TestStationFolder.FourEyesFolderIn(_directory), "four-eyes.sealed"), [1, 2, 3], Ct);
        Assert.True(_fourEyes.On);

        string blocked = Path.Combine(_directory, "blocked");
        await File.WriteAllTextAsync(blocked, "a file where the log's folder should be", Ct);
        using (var audit = new AuditLog(blocked, TestSeal.In(_directory), TimeProvider.System))
        using (StationEditor unrecorded = Editor(audit))
        {
            await Assert.ThrowsAsync<AuditUnavailableException>(() => unrecorded.SetFourEyesAsync(false, Luca, Ct));
        }

        Assert.True(_fourEyes.On);
        await _editor.SetFourEyesAsync(false, Luca, Ct);
        Assert.False(_fourEyes.On);
        Assert.Equal([AuditAction.FourEyesOff, AuditAction.FourEyesOn], (await _audit.FindAsync(new AuditQuery(), Ct)).Select(entry => entry.Action));
    }

    // A save the disk refuses leaves the file and its approval as they were:
    // tried with the record of who saves refused, then with the file itself
    // refused. Risk: a change in the file under the name of whoever saved
    // before, or an approval lost to a save that never was.
    [Fact]
    public async Task ASaveTheDiskRefuses_ChangesNothing()
    {
        await _editor.SetFourEyesAsync(true, Luca, Ct);
        await SaveAsync(Mario, "10.0.0.1");
        await ApproveAsync(Anna);
        string text = (await _folder.ReadAsync("line1", Ct))!;

        await Assert.ThrowsAsync<IOException>(() => _approvals.SavingAsync("line1", text, "{}", Luca, () => throw new IOException("The disk is full.")));
        Assert.Equal("Anna", _approvals.Of("line1", text).Approval?.By);

        Directory.Delete(DraftFolder.DirectoryIn(_directory), recursive: true);
        await File.WriteAllTextAsync(DraftFolder.DirectoryIn(_directory), "a file where the folder should be", Ct);
        await Assert.ThrowsAnyAsync<IOException>(() => SaveAsync(Luca, "10.0.0.2"));
        Assert.Equal(text, await _folder.ReadAsync("line1", Ct));
    }

    // A deleted file takes with it who saved and approved it, so a station
    // made later under its id starts from whoever makes it. Risk: names kept
    // for a file that is gone.
    [Fact]
    public async Task ADeletedFile_TakesItsRecordWithIt()
    {
        await SaveAsync(Mario, "10.0.0.1");
        Assert.True(File.Exists(DraftFile));

        await _editor.DeleteAsync("line1", Mario, Because, Ct);

        Assert.False(File.Exists(DraftFile));
    }

    private StationEditor Editor(AuditLog audit) => new(
        _folder,
        TestStationFolder.OnlineIn(_directory),
        TestStationFolder.VersionsIn(_directory),
        _online,
        _fourEyes,
        _approvals,
        _supervisor,
        new OneSecret(TestStation.Credential),
        new SignatureCheck(),
        audit,
        Matching,
        new LogAliases());

    private async Task<DraftApproval?> OnTheTileAsync() => Assert.Single(await _overview.ListAsync(Ct)).Approval;

    private Task<EditOutcome> ApplyAsync() => _editor.ApplySavedAsync(_directory, "line1", Mario, Because, Ct);

    // As the page does it: compared, then approved with the stamp compared.
    private async Task<EditOutcome> ApproveAsync(AuditActor by) =>
        await _editor.ApproveAsync("line1", (await _overview.CompareAsync("line1", Ct))!.Stamp, by, Ct);

    private async Task SaveAsync(AuditActor by, string host)
    {
        using JsonDocument body = JsonDocument.Parse(StationConfigJson.Serialize(TestStation.Config().ReachedAt(host)));
        Assert.Equal(EditStatus.Done, (await _editor.SaveAsync("line1", body.RootElement, null, by, Ct)).Status);
    }
}
