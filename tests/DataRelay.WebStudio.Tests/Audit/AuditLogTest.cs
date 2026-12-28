using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

public sealed class AuditLogTest : IDisposable
{
    private static readonly AuditActor Mario = new("mario", "session", "10.0.0.7");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-audit-").FullName;
    private readonly ManualClock _clock = new();
    private readonly DataSeal _seal;
    private readonly AuditLog _log;

    public AuditLogTest()
    {
        _seal = TestSeal.In(_directory);
        _log = new AuditLog(_directory, _seal, _clock);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string September => Path.Combine(_directory, "audit-2026-09.sealed");

    // Each entry carries the hash of the one before, and the first ever
    // written points at sixty-four zeros: that is what chains the log
    // together.
    [Fact]
    public async Task EachEntry_CarriesTheHashOfTheOneBefore()
    {
        await RecordAsync(3);

        string[] lines = SealedAuditLines.Open(_seal, September);
        using JsonDocument first = JsonDocument.Parse(lines[0]);
        using JsonDocument second = JsonDocument.Parse(lines[1]);

        Assert.Equal(new string('0', 64), first.RootElement.GetProperty("entry").GetProperty("previous").GetString());
        Assert.Equal(
            first.RootElement.GetProperty("hash").GetString(),
            second.RootElement.GetProperty("entry").GetProperty("previous").GetString());

        AuditVerification verification = await _log.VerifyAsync(Ct);
        Assert.True(verification.Intact);
        Assert.True(verification.FromOrigin);
        Assert.Equal(3, verification.Entries);
    }

    // A log opened again continues the numbering and the hash chain from the
    // last entry on disk, and verifies as intact. Restarting the service must
    // not break the chain or reuse numbers, or every restart would look like
    // tampering.
    [Fact]
    public async Task AfterARestart_TheChainGoesOn()
    {
        await RecordAsync(2);

        using var reopened = new AuditLog(_directory, _seal, _clock);
        AuditEntry next = await reopened.RecordAsync(Saved("line3"), Ct);

        Assert.Equal(3, next.Sequence);
        Assert.True((await reopened.VerifyAsync(Ct)).Intact);
    }

    // Each month has a file of its own, and the chain of hashes runs on
    // across them: the first entry of a month points at the last of the one
    // before.
    [Fact]
    public async Task ANewMonth_StartsAFile_AndTheChainCarriesAcross()
    {
        await RecordAsync(2);
        _clock.Advance(TimeSpan.FromDays(10));
        await RecordAsync(1);

        Assert.True(File.Exists(Path.Combine(_directory, "audit-2026-10.sealed")));
        Assert.Equal(2, File.ReadAllLines(September).Length);
        Assert.True((await _log.VerifyAsync(Ct)).Intact);
    }

    // An entry whose clock reads a month before the last entry's goes to the
    // last entry's file, with the time the clock gave, and the log stays
    // intact, also once opened again. Tried with the clock set back two
    // months, before and after a restart. A computer that starts with its
    // clock in the past would otherwise write to a file read before the
    // chain's end: verifying would report tampering that never happened, and
    // a restart would take the wrong end and number entries twice.
    [Fact]
    public async Task AClockSetBack_KeepsTheChainInOrder()
    {
        await RecordAsync(1);
        _clock.Advance(TimeSpan.FromDays(-60));
        AuditEntry early = await _log.RecordAsync(Saved("line3"), Ct);
        using var reopened = new AuditLog(_directory, _seal, _clock);
        AuditEntry next = await reopened.RecordAsync(Saved("line3"), Ct);

        Assert.Equal(["audit-2026-09.sealed"], Directory.GetFiles(_directory, "audit-*").Select(Path.GetFileName));
        Assert.Equal(7, early.Time.Month);
        Assert.Equal(3, next.Sequence);
        Assert.True((await reopened.VerifyAsync(Ct)).Intact);
    }

    // Archiving the oldest months is the operator's job, and must not read as
    // tampering; the log only says it no longer starts at the beginning.
    [Fact]
    public async Task OldestMonthArchived_IsNoBreak()
    {
        await RecordAsync(2);
        _clock.Advance(TimeSpan.FromDays(10));
        await RecordAsync(1);
        File.Delete(September);

        AuditVerification verification = await _log.VerifyAsync(Ct);

        Assert.True(verification.Intact);
        Assert.False(verification.FromOrigin);
        Assert.Equal(3, verification.First);
    }

    // Nothing of an entry stands in the file as text: neither the actor's
    // name nor the station's is in its bytes, yet the entry reads back. A
    // plain line would tell whoever copies the folder who changed what.
    [Fact]
    public async Task AnEntry_IsNotInTheFileAsText()
    {
        await _log.RecordAsync(Saved("press-line-7"), Ct);

        string written = Encoding.UTF8.GetString(File.ReadAllBytes(September));

        Assert.DoesNotContain("mario", written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("press-line-7", written, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("press-line-7", Assert.Single(await _log.FindAsync(new AuditQuery(), Ct)).Target);
    }

    // A line copied into another month's file does not open there, and is
    // reported unreadable where it now stands, while the month it came from
    // still checks. Tried with September's first line put in an August file.
    // Without the month in the sealing, lines could be shuffled between files
    // and still read as written.
    [Fact]
    public async Task ALineMovedToAnotherMonth_IsUnreadableThere()
    {
        await RecordAsync(1);
        string august = Path.Combine(_directory, "audit-2026-08.sealed");
        File.WriteAllLines(august, [File.ReadAllLines(September)[0]]);

        AuditVerification verification = await _log.VerifyAsync(Ct);

        Assert.Equal(new AuditProblem("audit-2026-08.sealed", 1, AuditProblemKind.Unreadable), Assert.Single(verification.Problems));
        Assert.Equal(1, verification.Entries);
    }

    // A line that no longer reads is reported once, where it stands, and the
    // entry after it is not reported out of chain for following a line whose
    // hash is unknown. Tried with the second of three entries overwritten.
    // Risk: one damaged line reported as two problems, sending an auditor to
    // look for a removal that never happened.
    [Fact]
    public async Task AnUnreadableLine_IsReportedOnce()
    {
        await RecordAsync(3);
        string[] lines = File.ReadAllLines(September);
        File.WriteAllLines(September, [lines[0], "not an entry", lines[2]]);

        AuditVerification verification = await _log.VerifyAsync(Ct);

        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 2, AuditProblemKind.Unreadable), Assert.Single(verification.Problems));
    }

    // After lines that no longer read, an entry is out of chain when its
    // number is further on than those lines can explain. Tried with the
    // second of four entries overwritten and the third removed: the fourth
    // follows one unreadable line but skips two numbers. Risk: entries
    // removed beside a damaged line hidden by it.
    [Fact]
    public async Task AfterAnUnreadableLine_AGapItCannotExplain_IsOutOfChain()
    {
        await RecordAsync(4);
        string[] lines = File.ReadAllLines(September);
        File.WriteAllLines(September, [lines[0], "not an entry", lines[3]]);

        AuditVerification verification = await _log.VerifyAsync(Ct);

        Assert.Equal(
            [new AuditProblem("audit-2026-09.sealed", 2, AuditProblemKind.Unreadable), new AuditProblem("audit-2026-09.sealed", 3, AuditProblemKind.OutOfChain)],
            verification.Problems);
    }

    // With a key that will not open, finding, checking and recording are all
    // refused as the log being unavailable, and the file stays as it was; once
    // the key opens again the chain goes on from where it was. Read anyway,
    // the log would look empty or wholly damaged, and an entry written then
    // would start a chain of its own.
    [Fact]
    public async Task WithAKeyThatWillNotOpen_TheLogIsUnavailable()
    {
        await RecordAsync(1);
        string keyFile = _seal.KeyFile!;
        byte[] working = File.ReadAllBytes(keyFile);
        byte[] before = File.ReadAllBytes(September);
        File.WriteAllBytes(keyFile, [1, 2, 3]);

        await Assert.ThrowsAsync<AuditUnavailableException>(() => _log.FindAsync(new AuditQuery(), Ct));
        await Assert.ThrowsAsync<AuditUnavailableException>(() => _log.VerifyAsync(Ct));
        using var reopened = new AuditLog(_directory, _seal, _clock);
        await Assert.ThrowsAsync<AuditUnavailableException>(() => reopened.RecordAsync(Saved("line2"), Ct));
        Assert.Equal(before, File.ReadAllBytes(September));

        File.WriteAllBytes(keyFile, working);
        Assert.Equal(2, (await reopened.RecordAsync(Saved("line2"), Ct)).Sequence);
    }

    // An entry edited by hand no longer matches its hash, and is reported at
    // its own line, once, rather than as everything after it being wrong.
    [Fact]
    public async Task AnEditedEntry_IsFoundWhereItWasEdited()
    {
        await RecordAsync(3);
        string[] lines = SealedAuditLines.Open(_seal, September);
        lines[1] = lines[1].Replace("mario", "luigi", StringComparison.Ordinal);
        SealedAuditLines.Write(_seal, September, lines);

        AuditVerification verification = await _log.VerifyAsync(Ct);

        AuditProblem problem = Assert.Single(verification.Problems);
        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 2, AuditProblemKind.Altered), problem);
    }

    // Recomputing the edited entry's own hash does not help: the next entry
    // still points at the old one.
    [Fact]
    public async Task AnEditedEntryWithItsHashRedone_BreaksTheChainAfterIt()
    {
        await RecordAsync(3);
        string[] lines = SealedAuditLines.Open(_seal, September);
        using (JsonDocument edited = JsonDocument.Parse(lines[1].Replace("mario", "luigi", StringComparison.Ordinal)))
        {
            string text = edited.RootElement.GetProperty("entry").GetRawText();
            string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            lines[1] = $$"""{"entry":{{text}},"hash":"{{hash}}"}""";
        }

        SealedAuditLines.Write(_seal, September, lines);

        AuditProblem problem = Assert.Single((await _log.VerifyAsync(Ct)).Problems);
        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 3, AuditProblemKind.OutOfChain), problem);
    }

    // An entry taken out of the middle shows up as a break in the chain,
    // reported at the line where it happened.
    [Fact]
    public async Task ARemovedEntry_BreaksTheChain()
    {
        await RecordAsync(3);
        SealedAuditLines.Write(_seal, September, SealedAuditLines.Open(_seal, September).Where((_, index) => index != 1));

        AuditProblem problem = Assert.Single((await _log.VerifyAsync(Ct)).Problems);
        Assert.Equal(AuditProblemKind.OutOfChain, problem.Kind);
        Assert.Equal(2, problem.Line);
    }

    // The newest entries cut off are found by the log that wrote them and by
    // one opened after, and never pass for the end: the entries that follow
    // leave their gap in the chain, and take none of their numbers. Tried
    // with the last two of three entries removed. Risk: whoever can write in
    // the folder removing the trace of what they did last, unseen as soon as
    // DataRelay writes again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNewestEntriesRemoved_AreMissed_AndStayAGap(bool restarted)
    {
        await RecordAsync(3);
        File.WriteAllLines(September, [File.ReadAllLines(September)[0]]);
        using var reopened = new AuditLog(_directory, _seal, _clock);
        AuditLog log = restarted ? reopened : _log;

        AuditVerification cut = await log.VerifyAsync(Ct);
        AuditEntry next = await log.RecordAsync(Saved("line4"), Ct);
        AuditVerification after = await log.VerifyAsync(Ct);

        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 2, AuditProblemKind.EndMissing), Assert.Single(cut.Problems));
        Assert.Equal(4, next.Sequence);
        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 2, AuditProblemKind.OutOfChain), Assert.Single(after.Problems));
    }

    // The month being written, removed whole, is entries missing; a month
    // gone by moved away with the last entry in it is archiving, and no
    // problem. Risk: the current file deleted passing for archiving, or an
    // administrator who archives on the first of the month told of tampering.
    [Theory]
    [InlineData(0, false)]
    [InlineData(10, true)]
    public async Task AWholeMonthRemoved_IsArchivingOnlyOnceItIsOver(int daysLater, bool intact)
    {
        await RecordAsync(1);
        File.Delete(September);
        _clock.Advance(TimeSpan.FromDays(daysLater));

        Assert.Equal(intact, (await _log.VerifyAsync(Ct)).Intact);
    }

    // The whole log removed before its month was over is noted by the next
    // entry, whether DataRelay was running or not, and the check reports it
    // from then on: the entries that follow have none before them to leave a
    // gap after. Tried with every month removed, and with the current one's
    // lines blanked, and the end kept apart left in its place. Risk: whoever
    // can write in the folder removing everything they did, and the check
    // calling the log whole as soon as somebody signs in.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheWholeLogRemoved_IsNoted_AndStaysAProblem(bool restarted, bool blanked)
    {
        await RecordAsync(3);
        File.Delete(September);
        if (blanked)
        {
            File.WriteAllText(September, "\n\n\n");
        }

        using var reopened = new AuditLog(_directory, _seal, _clock);
        AuditLog log = restarted ? reopened : _log;
        await log.RecordAsync(Saved("line4"), Ct);
        await log.RecordAsync(Saved("line4"), Ct);

        IReadOnlyList<AuditEntry> entries = await log.FindAsync(new AuditQuery(), Ct);
        Assert.Equal([AuditAction.StationSaved, AuditAction.StationSaved, AuditAction.AuditEndMissing], entries.Select(entry => entry.Action));
        Assert.Equal(4, entries[^1].Sequence);
        Assert.Equal(AuditProblemKind.OutOfChain, Assert.Single((await log.VerifyAsync(Ct)).Problems).Kind);
    }

    // Every month moved away once the last was over is archiving: the next
    // entry goes on from the last one without a note, and nothing is a
    // problem. Risk: an administrator who archives told of tampering for good.
    [Fact]
    public async Task EveryMonthArchived_IsNotedNowhere()
    {
        await RecordAsync(3);
        File.Delete(September);
        _clock.Advance(TimeSpan.FromDays(10));

        Assert.True(_log.IsArchivedWhole());
        AuditEntry next = await _log.RecordAsync(Saved("line4"), Ct);

        Assert.Equal(4, next.Sequence);
        Assert.True((await _log.VerifyAsync(Ct)).Intact);
    }

    // What says which entry was the last, when it is gone or does not open,
    // is noted once in the log, before the next entry: from there on the
    // log's end can be told again. Risk: the newest entries removed together
    // with what would show it, and nothing anywhere saying so.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEndKeptApart_WhenGone_IsNotedOnce(bool damaged)
    {
        await RecordAsync(2);
        string end = Path.Combine(_directory, "end.sealed");
        File.Delete(end);
        if (damaged)
        {
            File.WriteAllBytes(end, [1, 2, 3]);
        }

        using var reopened = new AuditLog(_directory, _seal, _clock);
        await reopened.RecordAsync(Saved("line3"), Ct);
        using var again = new AuditLog(_directory, _seal, _clock);
        await again.RecordAsync(Saved("line4"), Ct);

        IReadOnlyList<AuditEntry> entries = await again.FindAsync(new AuditQuery(), Ct);
        Assert.Equal(
            [AuditAction.StationSaved, AuditAction.StationSaved, AuditAction.AuditEndUnknown, AuditAction.StationSaved, AuditAction.StationSaved],
            entries.Select(entry => entry.Action));
        Assert.True((await again.VerifyAsync(Ct)).Intact);
    }

    // An end that cannot be kept, tried with a folder in its place, stops no
    // change: its entry is in the log already. Risk: a plant's changes
    // refused over a file the log can do without.
    [Fact]
    public async Task AnEndThatCannotBeKept_RefusesNoChange()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "end.sealed"));

        await RecordAsync(2);

        Assert.True((await _log.VerifyAsync(Ct)).Intact);
    }

    // What a crash halfway through a write leaves behind, tried with the first
    // half of a sealed line: it decodes, and fails only at its seal. The torn
    // line is reported for what it is, and the log carries on from the last
    // whole entry rather than refusing every change from then on.
    [Fact]
    public async Task ATornLastLine_IsReported_AndTheLogCarriesOn()
    {
        await RecordAsync(2);
        File.AppendAllText(September, File.ReadAllLines(September)[1][..40]);

        using var reopened = new AuditLog(_directory, _seal, _clock);
        AuditEntry next = await reopened.RecordAsync(Saved("line3"), Ct);

        Assert.Equal(3, next.Sequence);
        AuditProblem problem = Assert.Single((await reopened.VerifyAsync(Ct)).Problems);
        Assert.Equal(new AuditProblem("audit-2026-09.sealed", 3, AuditProblemKind.Unreadable), problem);
        Assert.Equal(3, (await reopened.FindAsync(new AuditQuery(), Ct)).Count);
    }

    // When the log cannot be written, recording fails with the dedicated
    // exception instead of going on unrecorded. A change that the log does
    // not hold must never look recorded.
    [Fact]
    public async Task WhereNothingCanBeWritten_RecordingIsRefused()
    {
        string notADirectory = Path.Combine(_directory, "taken");
        File.WriteAllText(notADirectory, "a file where the log's folder should be");
        using var log = new AuditLog(notADirectory, _seal, _clock);

        await Assert.ThrowsAsync<AuditUnavailableException>(() => log.RecordAsync(Saved("line3"), Ct));
    }

    // A change recorded and then failing is followed by an entry that says so
    // and points back at the first, so the log never claims a change that did
    // not happen.
    [Fact]
    public async Task AChangeThatFails_IsFollowedByAnEntrySayingSo()
    {
        await Assert.ThrowsAsync<IOException>(() =>
            _log.RecordAsync<bool>(Saved("line3"), () => throw new IOException("Disk full."), Ct));

        IReadOnlyList<AuditEntry> entries = await _log.FindAsync(new AuditQuery(), Ct);

        Assert.Equal(AuditAction.ChangeFailed, entries[0].Action);
        Assert.Equal(1, entries[0].Refers);
        Assert.Equal("Disk full.", entries[0].Detail);
        Assert.Equal(AuditAction.StationSaved, entries[1].Action);
    }

    // The entry is written before the change it describes, and if it cannot
    // be, the change never runs at all.
    [Fact]
    public async Task AChangeRefusedByTheLog_NeverRuns()
    {
        string notADirectory = Path.Combine(_directory, "taken");
        File.WriteAllText(notADirectory, string.Empty);
        using var log = new AuditLog(notADirectory, _seal, _clock);
        bool ran = false;

        await Assert.ThrowsAsync<AuditUnavailableException>(() =>
            log.RecordAsync(Saved("line3"), () => Task.FromResult(ran = true), Ct));

        Assert.False(ran);
    }

    // Searching the log returns the newest entries first, filtered by actor
    // (in any case), action and date and paged from where the page before
    // stopped, inside a monthly file and across them. If it did not, an
    // auditor would miss entries or see them twice.
    [Fact]
    public async Task Find_FiltersAndPagesBackwardsNewestFirst()
    {
        await RecordAsync(3);
        await _log.RecordAsync(new AuditRecord(AuditAction.SignedIn, new AuditActor("luigi", "session", null)), Ct);
        _clock.Advance(TimeSpan.FromDays(10));
        await RecordAsync(2);

        AuditPage page = await _log.FindPageAsync(new AuditQuery(Actor: "MARIO", Limit: 3), Ct);
        IReadOnlyList<AuditEntry> older = await _log.FindAsync(new AuditQuery(Actor: "mario", Before: page.Next), Ct);
        IReadOnlyList<AuditEntry> october = await _log.FindAsync(new AuditQuery(From: new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero)), Ct);

        Assert.Equal([6L, 5L, 3L], page.Entries.Select(found => found.Entry.Sequence));
        Assert.Equal([2L, 1L], older.Select(entry => entry.Sequence));
        Assert.Equal([6L, 5L], october.Select(entry => entry.Sequence));
        Assert.Equal(4, Assert.Single(await _log.FindAsync(new AuditQuery(Action: AuditAction.SignedIn), Ct)).Sequence);
    }

    // The page after one that stopped in an older month never opens the
    // newer months: each page starts where the one before stopped, so going
    // through the whole log reads it once. Tried with the newer month's file
    // held shut to every reader. Risk: an auditor going back through years
    // whose every page reads, and opens, everything newer again.
    [Fact]
    public async Task ThePageAfter_StartsWhereThePageBeforeStopped()
    {
        await RecordAsync(3);
        _clock.Advance(TimeSpan.FromDays(10));
        await RecordAsync(1);

        AuditPage first = await _log.FindPageAsync(new AuditQuery(Limit: 2), Ct);
        AuditPage second;
        using (new FileStream(Path.Combine(_directory, "audit-2026-10.sealed"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            second = await _log.FindPageAsync(new AuditQuery(Before: first.Next), Ct);
        }

        Assert.Equal([4L, 3L], first.Entries.Select(found => found.Entry.Sequence));
        Assert.Equal([2L, 1L], second.Entries.Select(found => found.Entry.Sequence));
        Assert.Null(second.Next);
    }

    // A search with both bounds returns the entries from the start included to
    // the end excluded and nothing else, so consecutive periods never show an
    // entry twice or miss one. Tried with six entries, one in the month before
    // the period, one earlier in the period's month, one exactly at its start,
    // one inside, one exactly at its end and one in the month after, the period
    // running from the 10th to the 20th. The risk: an auditor's period that
    // loses the entry made at its first instant, shows the one made at the
    // instant it ends, or lets through what lies on either side.
    [Fact]
    public async Task Find_WithBothBounds_IncludesTheStart_ExcludesTheEnd()
    {
        var from = new DateTimeOffset(2026, 10, 10, 6, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 10, 20, 18, 0, 0, TimeSpan.Zero);
        foreach (DateTimeOffset at in new[] { _clock.GetUtcNow(), new(2026, 10, 5, 0, 0, 0, TimeSpan.Zero), from, new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero), to, new(2026, 11, 5, 0, 0, 0, TimeSpan.Zero) })
        {
            _clock.Advance(at - _clock.GetUtcNow());
            await RecordAsync(1);
        }

        IReadOnlyList<AuditEntry> found = await _log.FindAsync(new AuditQuery(From: from, To: to), Ct);

        Assert.Equal([4L, 3L], found.Select(entry => entry.Sequence));
    }

    // Every field of an entry, including the list of changes, comes back from
    // the file exactly as it was recorded. The log is evidence: what is read
    // must be what was written.
    [Fact]
    public async Task AnEntry_ReadsBackAsItWasRecorded()
    {
        var record = new AuditRecord(
            AuditAction.StationApplied,
            Mario,
            "line3",
            "New cycle time agreed with production",
            [new AuditChange("Transactions[\"Load\"].TimeoutMs", "5000", "8000")]);

        AuditEntry written = await _log.RecordAsync(record, Ct);
        AuditEntry read = Assert.Single(await _log.FindAsync(new AuditQuery(), Ct));

        Assert.Equal(written with { Changes = null }, read with { Changes = null });
        Assert.Equal(record.Changes, read.Changes);
    }

    // An entry rewritten under the key without what DataRelay always writes
    // (its actor, a change's field) is found, marked altered, its missing
    // part absent (no actor's name and the way of acting none, an empty
    // field), and the search goes on, filtered by actor too. Hidden, it would
    // be an edit the auditor never sees; read with its null, it would crash
    // the search and the page that shows it.
    [Theory]
    [InlineData("\"actor\":{\"name\":\"mario\",\"via\":\"session\",\"address\":\"10.0.0.7\"}", "\"actor\":null", false, "plc")]
    [InlineData("\"field\":\"plc\"", "\"field\":null", true, "")]
    public async Task AnEntryLackingWhatDataRelayWrites_IsFoundAsAltered(string written, string rewritten, bool actorKept, string field)
    {
        await _log.RecordAsync(Saved("line3"), Ct);
        await _log.RecordAsync(new AuditRecord(AuditAction.StationSaved, Mario, "line3", Changes: [new AuditChange("plc", "a", "b")]), Ct);
        string[] lines = SealedAuditLines.Open(_seal, September);
        lines[1] = lines[1].Replace(written, rewritten, StringComparison.Ordinal);
        SealedAuditLines.Write(_seal, September, lines);

        AuditFound altered = (await _log.FindPageAsync(new AuditQuery(), Ct)).Entries[0];
        IReadOnlyList<AuditEntry> byActor = await _log.FindAsync(new AuditQuery(Actor: "mario"), Ct);

        Assert.False(altered.Intact);
        Assert.Equal(2, altered.Entry.Sequence);
        Assert.Equal(actorKept ? Mario : new AuditActor(null, AuditActor.Nobody, null), altered.Entry.Actor);
        Assert.Equal(field, Assert.Single(altered.Entry.Changes!).Field);
        Assert.Equal(actorKept ? [2L, 1L] : [1L], byActor.Select(entry => entry.Sequence));
    }

    public void Dispose()
    {
        _log.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private static AuditRecord Saved(string station) => new(AuditAction.StationSaved, Mario, station);

    private async Task RecordAsync(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await _log.RecordAsync(Saved("line3"), Ct);
        }
    }
}
