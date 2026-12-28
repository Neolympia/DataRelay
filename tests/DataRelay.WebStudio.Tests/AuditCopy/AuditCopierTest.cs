using System.Text;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Tests.Audit;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.AuditCopy;

// The copier against a syslog server over real TLS on loopback, with the
// product's real log on disk. The waits are shorter than the product's; what
// they decide is the same.
public sealed class AuditCopierTest : IAsyncLifetime
{
    private static readonly AuditActor Mario = new("mario", AuditActor.Session, "10.0.0.7");

    private static readonly AuditCopyTiming Quick = new(
        Connecting: TimeSpan.FromSeconds(5),
        Writing: TimeSpan.FromSeconds(5),
        Settling: TimeSpan.FromMilliseconds(50),
        FirstRetry: TimeSpan.FromMilliseconds(20),
        LastRetry: TimeSpan.FromMilliseconds(100),
        InterruptedAfter: TimeSpan.FromHours(1),
        ArrivedAfter: TimeSpan.Zero,
        ResentAfterLoss: 2,
        MostLinesAtOnce: 2,
        RestBetweenChunks: TimeSpan.FromMilliseconds(1));

    private static readonly AuditCopyTiming NotingAtOnce = Quick with { InterruptedAfter = TimeSpan.Zero };

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-copy-").FullName;
    private readonly List<AuditCopier> _copiers = [];

    private readonly LogAliases _aliases = new();

    private AuditLog _log = null!;
    private AuditCopySettings _settings = null!;
    private AuditCopyProgress _progress = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string AuditDirectory => Path.Combine(_root, "audit");

    private SealedFolder Folder => AuditCopySetup.FolderIn(_root, TestSeal.In(_root));

    public ValueTask InitializeAsync()
    {
        _log = new AuditLog(AuditDirectory, TestSeal.In(_root), TimeProvider.System);
        _settings = new AuditCopySettings(Folder);
        _progress = new AuditCopyProgress(Folder);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (AuditCopier copier in _copiers)
        {
            await copier.StopAsync(CancellationToken.None);
            copier.Dispose();
        }

        _log.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    // The syslog server's host, alone and with its port, becomes known to
    // the logs' aliases once the copier takes it up, so a log hides it
    // wherever it appears; tried with a host that does not resolve. A socket's or TLS's
    // error names the host alone, and would carry it into the journal.
    [Fact]
    public async Task TheServersHost_IsHiddenInTheLogs()
    {
        DataSeal seal = TestSeal.In(_root);
        Assert.True(_aliases.Begin(seal, LogAliases.SealedIn(_root, seal)));
        _settings.Save(new AuditCopyTarget("syslog.plant.invalid", 6514, null));

        await StartCopierAsync();

        await UntilAsync(() => _aliases.Hide("No such host is known: syslog.plant.invalid") == $"No such host is known: {_aliases.AliasOf("syslog.plant.invalid")}");
        Assert.Equal(_aliases.AliasOf("syslog.plant.invalid:6514"), _aliases.Hide("syslog.plant.invalid:6514"));
    }

    // Every entry reaches the server, those written before the copy started
    // and those written after, in order and each exactly as the line stands
    // in the file, so the copy can be compared with the original and its
    // hashes checked. Tried with three entries before the start and two after.
    // The risk: a copy that re-serializes or skips entries proves nothing.
    [Fact]
    public async Task EveryEntry_ReachesTheServerExactlyAsWritten()
    {
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        await StartCopierAsync();
        await RecordAsync(2);

        await UntilAsync(() => server.Messages.Count >= 5);

        string[] written = ReadLog();
        Assert.Equal(5, written.Length);
        Assert.Equal(written, server.Lines);
    }

    // A copier started again goes on from where the last one stopped, so
    // that a restart of the service does not send the whole log every time.
    // Tried with two entries before a restart and one after: the server ends
    // with three messages.
    [Fact]
    public async Task ARestart_SendsNothingAgain()
    {
        await using var server = new SyslogListener();
        await RecordAsync(2);
        _settings.Save(server.Target);
        AuditCopier first = await StartCopierAsync();
        await UntilCopiedAsync(server, 2);
        await first.StopAsync(Ct);

        await RecordAsync(1);
        await StartCopierAsync();
        await UntilAsync(() => server.Messages.Count >= 3);

        await Task.Delay(100, Ct);
        Assert.Equal(ReadLog(), server.Lines);
    }

    // With the server down the log goes on accepting entries, and the entries
    // written meanwhile arrive when it returns, after the note that the copy
    // stopped and with the note that it resumed; each note is written once
    // however many attempts fail. The risk: a syslog server's fault stopping
    // the plant's changes, or entries silently lost during an outage.
    [Fact]
    public async Task AServerDown_LosesNothing_AndIsNotedOnce()
    {
        (AuditCopier copier, int port) = await StartCopierToAGoneServerAsync();

        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);
        Assert.Equal(AuditCopyProblem.Unreachable, copier.Status.Problem);
        await RecordAsync(3);

        await using var server = new SyslogListener(port: port);
        _settings.Save(server.Target);

        await UntilAsync(() => server.Lines.Any(line => line.Contains(nameof(AuditAction.AuditCopyResumed), StringComparison.Ordinal)));

        IReadOnlyList<AuditEntry> entries = await _log.FindAsync(new AuditQuery(Limit: 100), Ct);
        Assert.Single(entries, entry => entry.Action == AuditAction.AuditCopyResumed);
        Assert.Single(entries, entry => entry.Action == AuditAction.AuditCopyInterrupted);
        Assert.Equal(3, entries.Count(entry => entry.Action == AuditAction.SignedIn));
        await UntilAsync(() => server.Messages.Count == entries.Count);
        Assert.Equal(ReadLog(), server.Lines);
    }

    // A connection the server drops may have taken the last entries with it,
    // since syslog over TLS has no acknowledgement: the last few are sent
    // again rather than risking them. Tried with four entries, a drop, and a
    // fifth: the last two before the drop arrive twice, and nothing is missing.
    [Fact]
    public async Task ALostConnection_SendsTheLastEntriesAgain()
    {
        await using var server = new SyslogListener();
        await RecordAsync(4);
        _settings.Save(server.Target);
        AuditCopier copier = await StartCopierAsync();
        await UntilCopiedAsync(server, 4);

        server.DropConnections();
        await UntilAsync(() => server.Messages.Count == 6);
        await RecordAsync(1);

        await UntilAsync(() => server.Messages.Count == 7);
        string[] written = ReadLog();
        Assert.Equal([.. written[..4], .. written[2..5]], server.Lines);
        Assert.Equal(AuditCopyState.Copying, copier.Status.State);
    }

    // The progress belongs to a server: another one starts from the first
    // entry, since it has received nothing. A new certificate for the same
    // server changes nothing about what it holds, so the copy goes on. Tried
    // both ways with three entries.
    [Fact]
    public async Task ANewServer_StartsFromTheFirstEntry_ANewCertificateDoesNot()
    {
        await using var first = new SyslogListener();
        await using var second = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(first.Target);
        await StartCopierAsync();
        await UntilCopiedAsync(first, 3);

        Assert.Equal(3, _progress.Read(first.Target with { TrustedCertificates = null }).Sequence);

        _settings.Save(second.Target);
        await UntilAsync(() => second.Messages.Count == 3);
        Assert.Equal(ReadLog(), second.Lines);
    }

    // A server whose certificate is not the trusted one gets nothing, whether
    // no certificate was declared and the machine does not trust it, another
    // was declared, or it was issued to another name: the entries name people
    // and addresses, and a copy sent to an impostor is no copy.
    [Theory]
    [InlineData("noneDeclared")]
    [InlineData("anotherDeclared")]
    [InlineData("anotherName")]
    public async Task AnUntrustedServer_GetsNothing(string how)
    {
        await using var other = new SyslogListener();
        await using var server = how == "anotherName" ? new SyslogListener("elsewhere.example") : new SyslogListener();
        await RecordAsync(1);
        _settings.Save(how switch
        {
            "noneDeclared" => server.Target with { TrustedCertificates = null },
            "anotherDeclared" => server.Target with { TrustedCertificates = other.CertificatePem },
            _ => server.Target,
        });
        AuditCopier copier = await StartCopierAsync();

        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);

        Assert.Equal(AuditCopyProblem.Certificate, copier.Status.Problem);
        await Task.Delay(100, Ct);
        Assert.Empty(server.Messages);
    }

    // With no server set, nothing is attempted and recording goes on as ever;
    // removing the server stops the copy at once and what follows stays home.
    [Fact]
    public async Task RemovingTheServer_StopsTheCopy()
    {
        await using var server = new SyslogListener();
        AuditCopier copier = await StartCopierAsync();
        Assert.Equal(AuditCopyState.Off, copier.Status.State);

        await RecordAsync(1);
        _settings.Save(server.Target);
        await UntilAsync(() => server.Messages.Count == 1);

        _settings.Save(null);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Off);
        await RecordAsync(1);

        await Task.Delay(100, Ct);
        Assert.Single(server.Messages);
    }

    // A note that the copy stopped is written once for an outage, however many
    // attempts fail and however many times the service restarts during it: the
    // mark is kept with the progress. Tried against a server failing every
    // attempt at once, across one restart. Without it, an outage would fill a
    // log kept for good.
    [Fact]
    public async Task TheNote_IsWrittenOnce_AcrossAttemptsAndRestarts()
    {
        await using var server = new SyslogListener("elsewhere.example");
        _settings.Save(server.Target);
        AuditCopier first = await StartCopierAsync(NotingAtOnce);
        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);
        await Task.Delay(200, Ct);
        await first.StopAsync(Ct);

        AuditCopier second = await StartCopierAsync(NotingAtOnce);
        await UntilAsync(() => second.Status.State == AuditCopyState.Lost);
        await Task.Delay(200, Ct);

        IReadOnlyList<AuditEntry> entries = await _log.FindAsync(new AuditQuery(Limit: 100), Ct);
        Assert.Single(entries, entry => entry.Action == AuditAction.AuditCopyInterrupted);
    }

    // A settings file that cannot be read, because it will not open, is not
    // JSON or holds a destination that could not work, stops the copy and says
    // so instead of looking like a copy nobody set up, and it does not stop the
    // service; saving a destination repairs it. Tried with bytes that are no
    // sealed file, with broken JSON, with port 0 and with no host. The risk:
    // a damaged file silently ending the copy while the page says nothing is
    // wrong.
    [Theory]
    [InlineData(null)]
    [InlineData("{ not json")]
    [InlineData("""{"Host":"localhost","Port":0}""")]
    [InlineData("""{"Port":6514}""")]
    public async Task AnUnreadableSettingsFile_IsReported_AndASaveRepairsIt(string? content)
    {
        if (content is null)
        {
            Folder.Write(AuditCopyProgress.FileName, [1]);
            await File.WriteAllBytesAsync(Folder.PathOf(AuditCopySettings.FileName), [1, 2, 3], Ct);
        }
        else
        {
            Folder.Write(AuditCopySettings.FileName, Encoding.UTF8.GetBytes(content));
        }

        _settings = new AuditCopySettings(Folder);

        AuditCopier copier = await StartCopierAsync();
        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);
        Assert.Equal(AuditCopyProblem.Settings, copier.Status.Problem);

        await using var server = new SyslogListener();
        _settings.Save(server.Target);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Copying);
    }

    // What is to go again after a loss is saved when the loss happens, so a
    // restart before the server returns does not skip it. Tried with four
    // entries, the server gone, a restart, and the server back: the last two
    // arrive. Keeping it only in memory would lose them for good.
    [Fact]
    public async Task WhatIsToGoAgain_SurvivesARestart()
    {
        var gone = new SyslogListener();
        int port = gone.Port;
        await RecordAsync(4);
        _settings.Save(gone.Target);
        AuditCopier first = await StartCopierAsync();
        await UntilCopiedAsync(gone, 4);

        await gone.DisposeAsync();
        await UntilAsync(() => first.Status.State == AuditCopyState.Lost && first.Status.CopiedThrough == 2);
        await first.StopAsync(Ct);

        await using var back = new SyslogListener(port: port);
        _settings.Save(back.Target);
        await StartCopierAsync();
        await UntilAsync(() => back.Messages.Count == 2);

        Assert.Equal(ReadLog()[2..4], back.Lines);
    }

    // A log that ends before what the server holds, because its files were
    // removed or a backup restored, is noted in the log, and the entries
    // written after it still go although their numbers were already used.
    // Tried with three entries copied, the folder emptied, the service
    // restarted and one new entry. The risk: every later entry silently never
    // leaving, and the removal the copy exists to reveal passing unseen.
    [Fact]
    public async Task ALogShorterThanItsCopy_IsNoted_AndTheCopyGoesOn()
    {
        await using var server = new SyslogListener();
        await CopyThreeThenDeleteTheLogAsync(server);
        _log = new AuditLog(AuditDirectory, TestSeal.In(_root), TimeProvider.System);
        await RecordAsync(1);

        await StartCopierAsync();
        await UntilAsync(() => server.Messages.Count == 5);

        Assert.Equal(ReadLog(), server.Lines.Skip(3));
        Assert.Single(await _log.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyLogShorter), Ct));
    }

    // A log whose months were all archived, the last one over, is no log cut
    // short: the copy goes on from the next entry and notes nothing. Tried with
    // three entries copied, their month moved away and a new copier started in
    // a later one. Risk: an administrator who archives told of tampering in a
    // log kept for good, and the alarm that matters no longer believed.
    [Fact]
    public async Task ALogArchivedWhole_IsNotTakenForOneCutShort()
    {
        var clock = new ManualClock();
        UseALogAt(clock);
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        AuditCopier first = await StartCopierAsync();
        await UntilCopiedAsync(server, 3);
        await first.StopAsync(Ct);
        File.Delete(Directory.GetFiles(AuditDirectory, "audit-*.sealed").Single());
        clock.Advance(TimeSpan.FromDays(40));

        AuditCopier second = await StartCopierAsync();
        await UntilAsync(() => second.Status.State == AuditCopyState.Copying);
        await RecordAsync(1);
        await UntilAsync(() => server.Messages.Count == 4);

        Assert.Empty(await _log.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyLogShorter), Ct));
    }

    // An entry sent and then taken out of the log is missed even when the ones
    // written after have gone past its number, or taken it: the log goes
    // again as it stands and notes it. Tried with the last of three entries
    // removed, and with it what the log keeps to know its end, then three more
    // recorded. Risk: whoever cut the log only having to wait for as many
    // entries as they removed, for the copy to call it whole and never send
    // the ones that took those numbers.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEntrySentAndRemoved_IsMissed_EvenOnceOthersWentPastIt(bool numbersTakenAgain)
    {
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        AuditCopier first = await StartCopierAsync();
        await UntilCopiedAsync(server, 3);
        await first.StopAsync(Ct);
        _log.Dispose();
        string month = Directory.GetFiles(AuditDirectory, "audit-*.sealed").Single();
        await File.WriteAllLinesAsync(month, (await File.ReadAllLinesAsync(month, Ct))[..2], Ct);
        if (numbersTakenAgain)
        {
            File.Delete(Path.Combine(AuditDirectory, "end.sealed"));
        }

        _log = new AuditLog(AuditDirectory, TestSeal.In(_root), TimeProvider.System);
        await RecordAsync(3);
        await StartCopierAsync();

        await UntilNotedAsync(AuditAction.AuditCopyLogShorter);
        await UntilAsync(() => server.Messages.Count == 3 + ReadLog().Length);
        Assert.Equal(ReadLog(), server.Lines.Skip(3));
    }

    // Lines taken out while the copy runs are missed at the next entry
    // written, whether the file is then shorter than what was read of it or
    // has grown past it, and no entry written after is passed over. Tried
    // with the last two of three entries removed and one recorded, and with
    // the last removed and two recorded. Risk: the copy reading on from the
    // middle of a line, dropping entries nobody then knows were written.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public async Task LinesRemovedWhileTheCopyRuns_AreMissed(int kept, int recorded)
    {
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        await StartCopierAsync();
        await UntilCopiedAsync(server, 3);

        string month = Directory.GetFiles(AuditDirectory, "audit-*.sealed").Single();
        await File.WriteAllLinesAsync(month, (await File.ReadAllLinesAsync(month, Ct))[..kept], Ct);
        await RecordAsync(recorded);

        await UntilNotedAsync(AuditAction.AuditCopyLogShorter);
        await UntilAsync(() => server.Messages.Count == 3 + ReadLog().Length);
        Assert.Equal(ReadLog(), server.Lines.Skip(3));
    }

    // What was sent too recently to be taken for arrived goes again after a
    // loss, however many entries it is, and after a restart too. Tried with
    // four entries where a loss alone sends the last two again. Risk: whoever
    // stands between dropping what is sent, one connection after another, and
    // entries the server never had counted as copied.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsNotYetTakenForArrived_GoesAgain(bool restart)
    {
        AuditCopyTiming slow = Quick with { ArrivedAfter = TimeSpan.FromHours(1) };
        await using var server = new SyslogListener();
        await RecordAsync(4);
        _settings.Save(server.Target);
        AuditCopier copier = await StartCopierAsync(slow);
        await UntilCopiedAsync(server, 4);

        if (restart)
        {
            await copier.StopAsync(Ct);
            await StartCopierAsync(slow);
        }
        else
        {
            server.DropConnections();
        }

        await UntilAsync(() => server.Messages.Count == 8);
        Assert.Equal([.. ReadLog(), .. ReadLog()], server.Lines);
    }

    // An entry is taken for arrived by time alone, with nothing else sent, so
    // that a restart long after does not send it again. Risk: a large log
    // copied once and going whole again at every restart until the next change.
    [Fact]
    public async Task AnEntrySentLongAgo_IsTakenForArrived_WithNothingElseHappening()
    {
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        await StartCopierAsync(Quick with { ArrivedAfter = TimeSpan.FromMilliseconds(300) });
        await UntilCopiedAsync(server, 3);

        await Task.Delay(TimeSpan.FromSeconds(1), Ct);

        Assert.Equal(3, _progress.Read(server.Target).Sequence);
    }

    // A server that keeps taking connections and dropping them soon after is
    // one outage: noted once it has lasted as long as one that never answers,
    // and never resumed. Tried with connections that each live past the time
    // that makes them count. Risk: whoever stands between keeping the copy
    // from ever arriving with the log saying nothing, or saying at every
    // connection that it came back.
    [Fact]
    public async Task ConnectionsThatNeverLast_AreOneOutage()
    {
        await using var server = new SyslogListener(closesAfter: TimeSpan.FromMilliseconds(200));
        await RecordAsync(1);
        _settings.Save(server.Target);
        await StartCopierAsync(Quick with { InterruptedAfter = TimeSpan.FromSeconds(1) });

        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);

        Assert.Equal(1, await CountAsync(AuditAction.AuditCopyInterrupted));
        Assert.Equal(0, await CountAsync(AuditAction.AuditCopyResumed));
    }

    // The entry written just before the settings change still goes to the
    // server being left, even when the copier is busy as both happen, since it
    // is the one saying the copy was stopped or moved. Tried while the copier
    // rests between two chunks. The risk: a copy that goes quiet without
    // saying who ended it.
    [Fact]
    public async Task TheEntryBeforeAChange_StillReachesTheServerBeingLeft()
    {
        await using var server = new SyslogListener();
        await RecordAsync(2);
        _settings.Save(server.Target);
        await StartCopierAsync(Quick with { RestBetweenChunks = TimeSpan.FromMilliseconds(500) });
        await UntilCopiedAsync(server, 2);

        await RecordAsync(1);
        _settings.Save(null);

        await UntilAsync(() => server.Messages.Count == 3);
        Assert.Equal(ReadLog(), server.Lines);
    }

    // A server that accepts and closes at once has not returned: the outage
    // stays one outage, noted once and never "resumed", and the mark does not
    // sink towards the first entry connection after connection. Tried with
    // three entries against such a server for a good many attempts. The risk:
    // a log saying the copy works while nothing arrives.
    [Fact]
    public async Task AServerThatClosesAtOnce_HasNotReturned()
    {
        await using var server = new SyslogListener(closesAtOnce: true);
        await RecordAsync(3);
        _settings.Save(server.Target);
        _progress.Save(server.Target, new AuditCopyProgress.Mark(3, Interrupted: false, await NewestAsync()));
        AuditCopier copier = await StartCopierAsync(NotingAtOnce);

        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);
        await Task.Delay(400, Ct);

        Assert.Equal(AuditCopyState.Lost, copier.Status.State);
        Assert.Equal(3, _progress.Read(server.Target).Sequence);
        Assert.Empty(await _log.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyResumed), Ct));
    }

    // A server that sends without end is no syslog server: its connection
    // counts as closed, the outage is noted, and the copier stops when asked.
    // Risk: whoever answers at the server's address keeping a processor busy
    // and the copy for ever about to connect, with nobody told.
    [Fact]
    public async Task AServerThatNeverStopsTalking_IsAnOutage()
    {
        await using var server = new SyslogListener(talks: true);
        await RecordAsync(1);
        _settings.Save(server.Target);
        AuditCopier copier = await StartCopierAsync(NotingAtOnce);

        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);

        await copier.StopAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(AuditCopyState.Lost, copier.Status.State);
    }

    // A line altered so that its time is no longer text still goes, with no
    // time in the header, and the copy carries on: one altered line, which is
    // what the copy exists to show, must not stop it. Stopping would also
    // stop the service, at every start. Tried with a time that is a number.
    [Fact]
    public async Task ALineWithATimeThatIsNotText_StillGoes()
    {
        await using var server = new SyslogListener();
        await RecordAsync(2);
        string file = Directory.GetFiles(AuditDirectory, "audit-*.sealed").Single();
        string[] lines = SealedAuditLines.Open(TestSeal.In(_root), file);
        lines[0] = System.Text.RegularExpressions.Regex.Replace(lines[0], "\"time\":\"[^\"]*\"", "\"time\":123");
        SealedAuditLines.Write(TestSeal.In(_root), file, lines);

        _settings.Save(server.Target);
        await StartCopierAsync();
        await UntilAsync(() => server.Messages.Count == 2);

        Assert.Contains("\"time\":123", server.Lines[0], StringComparison.Ordinal);
    }

    // A fault nobody foresaw only stops the copy, which says so and tries
    // again: an exception leaving a background service would stop the whole
    // application, the engine with it. Provoked with a chunk size of zero,
    // which the real settings never hold.
    [Fact]
    public async Task AnUnforeseenFault_DoesNotStopTheService()
    {
        await using var server = new SyslogListener();
        await RecordAsync(1);
        _settings.Save(server.Target);
        AuditCopier copier = await StartCopierAsync(Quick with { MostLinesAtOnce = 0 });

        await UntilAsync(() => copier.Status.Problem == AuditCopyProblem.Local);
        await Task.Delay(200, Ct);

        Assert.False(copier.ExecuteTask!.IsCompleted);
    }

    // A connection that fails with an error of its own while the service is
    // stopping ends the copy as a stop does, never as a fault: on Linux a name
    // being looked up is not cancelled but fails, and that error leaving the
    // service would make DataRelay end as failed each time it is stopped with
    // its syslog server out of reach. Provoked with a clock that asks for the
    // stop and fails as the connection starts.
    [Fact]
    public async Task AFailureWhileStopping_IsAStop()
    {
        using var stop = new CancellationTokenSource();
        _settings.Save(new AuditCopyTarget("localhost", 6514, null));
        AuditCopier copier = await StartCopierAsync(clock: new ClockFailingAtTheStop(stop), stop: stop.Token);

        await UntilAsync(() => copier.ExecuteTask!.IsCompleted);

        Assert.Null(copier.ExecuteTask!.Exception);
    }

    // An interruption is noted when it has lasted long enough, even if the
    // next attempt is due much later: attempts grow further apart, and a note
    // waiting for one could miss an outage that ends before it. Tried with
    // attempts an hour apart and the note due after 100 ms.
    [Fact]
    public async Task TheNote_DoesNotWaitForTheNextAttempt()
    {
        await using var server = new SyslogListener("elsewhere.example");
        _settings.Save(server.Target);
        await StartCopierAsync(Quick with
        {
            FirstRetry = TimeSpan.FromHours(1),
            LastRetry = TimeSpan.FromHours(1),
            InterruptedAfter = TimeSpan.FromMilliseconds(100)
        });

        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);
    }

    // The note that the copy resumed is remembered on disk at once: the mark
    // saying the stop was noted is cleared as soon as the resumed note is in
    // the log, so a start that follows before anything else is saved does not
    // find a stop still to be answered. Tried with two entries, a progress mark
    // at the number the resumed note will take and saying the stop was noted, so
    // that nothing is left to send and nothing else saves the mark. The risk: a
    // restart that believes the copy is still down and writes a second note of
    // its return.
    [Fact]
    public async Task TheNoteOfAReturn_IsRememberedOnDiskAtOnce()
    {
        await using var server = new SyslogListener();
        await RecordAsync(2);
        _settings.Save(server.Target);
        AuditCopyProgress.Sent newest = await NewestAsync();
        _progress.Save(server.Target, new AuditCopyProgress.Mark(3, Interrupted: true, newest));
        AuditCopier copier = await StartCopierAsync(NotingAtOnce);

        await UntilCountAsync(AuditAction.AuditCopyResumed, 1);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Copying);
        await copier.StopAsync(Ct);

        Assert.Equal(new AuditCopyProgress.Mark(3, Interrupted: false, newest), _progress.Read(server.Target));
    }

    // A note that the copy stopped is followed by one that it resumed, each
    // written once for each outage: the note of the return comes when a
    // connection holds, never at the first one, and the mark that says the
    // stop was noted is cleared, in memory and on disk, so the next outage is
    // noted again. Tried with an outage, a return, a second outage and a second
    // return, then the progress read as a restart would read it. The risk: a
    // log that never says the copy came back, never says the second outage
    // happened, or says at every start that it had been interrupted.
    [Fact]
    public async Task EachOutage_IsNotedOnce_AndSoIsEachReturn()
    {
        var first = new SyslogListener();
        int port = first.Port;
        await RecordAsync(1);
        _settings.Save(first.Target);
        AuditCopier copier = await StartCopierAsync(NotingAtOnce);
        await UntilCopiedAsync(first, 1);
        Assert.Equal(0, await CountAsync(AuditAction.AuditCopyInterrupted));
        Assert.Equal(0, await CountAsync(AuditAction.AuditCopyResumed));

        await first.DisposeAsync();
        await UntilCountAsync(AuditAction.AuditCopyInterrupted, 1);
        var second = new SyslogListener(port: port);
        _settings.Save(second.Target);
        await UntilCountAsync(AuditAction.AuditCopyResumed, 1);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Copying);

        await second.DisposeAsync();
        await UntilCountAsync(AuditAction.AuditCopyInterrupted, 2);
        await using var third = new SyslogListener(port: port);
        _settings.Save(third.Target);
        await UntilCountAsync(AuditAction.AuditCopyResumed, 2);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Copying);
        await copier.StopAsync(Ct);

        Assert.Equal(2, await CountAsync(AuditAction.AuditCopyInterrupted));
        Assert.Equal(2, await CountAsync(AuditAction.AuditCopyResumed));
        Assert.False(new AuditCopyProgress(Folder).Read(third.Target).Interrupted);
    }

    // A note the log cannot take is not counted as written: the mark that says
    // the stop was noted is set only once the entry is in the log, so the next
    // attempt tries again and the entry arrives as soon as the log can be
    // written. Tried with an outage longer than the time that calls for a note,
    // the log unwritable through several attempts, then writable. The risk: an
    // outage the log never mentions, because the one time it was noted the
    // disk was full.
    [Fact]
    public async Task ANoteTheLogCannotTake_IsWrittenOnceItCan()
    {
        var clock = new ManualClock();
        UseALogAt(clock);
        string blocked = BlockTheMonthOf(clock);
        (AuditCopier copier, _) = await StartCopierToAGoneServerAsync();
        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);
        await Task.Delay(300, Ct);

        Directory.Delete(blocked);

        await UntilNotedAsync(AuditAction.AuditCopyInterrupted);
    }

    // A log that now ends before what was sent is forgotten at once, on disk
    // and not only in memory: the progress then says nothing was sent, so a
    // restart before anything new is written sends every entry again, those
    // whose numbers were already used included. Tried with three entries
    // copied, the log emptied and unable to take the note, the copier stopped
    // as soon as it forgot, then two entries written and a new copier. The risk:
    // a copy that resumes from the old, higher mark and never sends the new
    // entries that reuse low numbers.
    [Fact]
    public async Task ALogShorterThanItsCopy_IsForgottenOnDisk_BeforeAnythingNewIsWritten()
    {
        var clock = new ManualClock();
        UseALogAt(clock);
        await using var server = new SyslogListener();
        await CopyThreeThenDeleteTheLogAsync(server);
        string blocked = BlockTheMonthOf(clock);
        _log = new AuditLog(AuditDirectory, TestSeal.In(_root), clock);
        AuditCopier second = await StartCopierAsync();
        await UntilAsync(() => second.Status is { State: AuditCopyState.Copying, CopiedThrough: 0 });
        await second.StopAsync(Ct);

        Assert.Equal(0, _progress.Read(server.Target).Sequence);

        Directory.Delete(blocked);
        await RecordAsync(2);
        await StartCopierAsync();
        await UntilAsync(() => server.Messages.Count == 5);

        Assert.Equal(ReadLog(), server.Lines.Skip(3));
    }

    // Stopping the copy forgets the destination for good: the setting is gone
    // from the disk, so the next start finds no target and copies nowhere.
    // Tried by setting a destination, stopping, and reading the settings as a
    // restart would. The risk: a copy an administrator stopped, which starts
    // again at the next restart.
    [Fact]
    public void AStoppedCopy_DoesNotComeBackAtTheNextStart()
    {
        _settings.Save(new AuditCopyTarget("syslog.plant", 6514, null));
        Assert.NotNull(new AuditCopySettings(Folder).Current);

        _settings.Save(null);

        var restarted = new AuditCopySettings(Folder);
        Assert.Null(restarted.Current);
        Assert.False(restarted.Unreadable);
    }

    // Retries come 5 seconds after the first failure and then twice as far
    // apart each time, up to a minute, whatever the outage has lasted; one
    // falls exactly when the interruption is due to be noted, shortening the
    // wait that would have gone past it, and the note is written at that
    // attempt, the moment the outage has lasted as long as the time that calls
    // for one. Tried on a clock moved by hand with a server that refuses every
    // connection, a note due at 25 seconds: waits of 5, 10, 10 (not 20), then
    // 40, 60 and 60, no note before the attempt at 25 and one at it. The risk:
    // a server hammered as fast as the machine can, one nobody tries again
    // for an hour, or an outage noted much later than it should be.
    [Fact]
    public async Task TheRetries_GrowApart_AndOneFallsWhenTheNoteIsDue()
    {
        var clock = new SteppedClock();
        AuditCopyTiming timing = SteppedTiming with { InterruptedAfter = TimeSpan.FromSeconds(25) };
        await SaveARefusingServerAsync();
        await StartCopierAsync(timing, clock);

        for (int attempt = 0; attempt < ClampedRetries.Length; attempt++)
        {
            TimeSpan wait = await NextRetryAsync(clock, timing, attempt);
            Assert.Equal(ClampedRetries[attempt], wait);
            Assert.Equal(attempt >= 3 ? 1 : 0, await CountAsync(AuditAction.AuditCopyInterrupted));
            clock.Advance(wait);
        }
    }

    // Once the interruption is noted, retries keep their pace and are no
    // longer shortened to the time that calls for a note: that time has
    // passed, and a note already in the log is never written again. Tried with
    // the mark already saying the note was written, a note due after 3 seconds
    // and a first retry at 5: waits of 5, 10, 20, 40, 60 and 60, and no note.
    // The risk: a retry loop that spins on the time of a note it has already
    // written.
    [Fact]
    public async Task ANotedOutage_KeepsTheFullPaceOfRetries()
    {
        var clock = new SteppedClock();
        AuditCopyTiming timing = SteppedTiming with { InterruptedAfter = TimeSpan.FromSeconds(3) };
        AuditCopyTarget target = await SaveARefusingServerAsync();
        _progress.Save(target, new AuditCopyProgress.Mark(0, Interrupted: true, Newest: null));
        await StartCopierAsync(timing, clock);

        for (int attempt = 0; attempt < FullPaceRetries.Length; attempt++)
        {
            TimeSpan wait = await NextRetryAsync(clock, timing, attempt);
            Assert.Equal(FullPaceRetries[attempt], wait);
            clock.Advance(wait);
        }

        Assert.Equal(0, await CountAsync(AuditAction.AuditCopyInterrupted));
    }

    // A first copy goes in chunks with a rest between each full one and none
    // after the last: the rest is what keeps a large log from swamping the
    // server. Tried with five entries, two to a chunk and a clock moved by hand:
    // two arrive and nothing more until the rest is over, two more after it,
    // and the fifth after the second rest with no third. The risk: the whole
    // log sent as fast as the network allows.
    [Fact]
    public async Task EachFullChunk_IsFollowedByARest_TheLastIsNot()
    {
        var clock = new SteppedClock();
        AuditCopyTiming timing = SteppedTiming with { RestBetweenChunks = TimeSpan.FromSeconds(33) };
        await using var server = new SyslogListener();
        await RecordAsync(5);
        _settings.Save(server.Target);
        await StartCopierAsync(timing, clock);

        await UntilAsync(() => clock.Waits.Contains(timing.Settling));
        clock.Advance(timing.Settling);

        await UntilAsync(() => clock.Waits.Count(wait => wait == timing.RestBetweenChunks) == 1);
        await UntilAsync(() => server.Messages.Count >= 2);
        Assert.Equal(2, server.Messages.Count);

        clock.Advance(timing.RestBetweenChunks);
        await UntilAsync(() => clock.Waits.Count(wait => wait == timing.RestBetweenChunks) == 2);
        await UntilAsync(() => server.Messages.Count >= 4);
        Assert.Equal(4, server.Messages.Count);

        clock.Advance(timing.RestBetweenChunks);
        await UntilAsync(() => server.Messages.Count == 5);
        Assert.Equal(2, clock.Waits.Count(wait => wait == timing.RestBetweenChunks));
        Assert.Equal(ReadLog(), server.Lines);
    }

    // A server that accepts and closes within the time a connection must hold
    // to count as one has not returned, even though it did not close at the
    // very moment of accepting: no note that the copy resumed, and no copying
    // status. Tried with a server closing 150 ms after the handshake against
    // a settling time of ten seconds, the interruption already noted, over
    // several connections. The risk: a log saying the copy works while nothing
    // lasts.
    [Fact]
    public async Task AServerThatClosesSoonAfterAccepting_HasNotReturned()
    {
        await using var server = new SyslogListener(closesAfter: TimeSpan.FromMilliseconds(150));
        _settings.Save(server.Target);
        _progress.Save(server.Target, new AuditCopyProgress.Mark(0, Interrupted: true, Newest: null));
        AuditCopier copier = await StartCopierAsync(Quick with { Settling = TimeSpan.FromSeconds(10) });

        await UntilAsync(() => server.Accepted >= 3);
        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);

        Assert.Equal(0, await CountAsync(AuditAction.AuditCopyResumed));
        Assert.True(_progress.Read(server.Target).Interrupted);
    }

    // The progress that cannot be saved, because the disk refuses it, never
    // stops the copy: the entries still reach the server, in one connection,
    // and only what was sent since the last save would go again at a restart.
    // Tried with a folder in place of the progress file, three entries and two
    // to a chunk. The risk: a copy that stops, or sends the log again and
    // again, because a file could not be written.
    [Fact]
    public async Task AProgressThatCannotBeSaved_DoesNotStopTheCopy()
    {
        await using var server = new SyslogListener();
        await RecordAsync(3);
        _settings.Save(server.Target);
        Directory.CreateDirectory(Folder.PathOf(AuditCopyProgress.FileName));
        AuditCopier copier = await StartCopierAsync();

        await UntilAsync(() => server.Messages.Count >= 3 && copier.Status.CopiedThrough == 3);
        await Task.Delay(200, Ct);

        Assert.Equal(ReadLog(), server.Lines);
        Assert.Equal(AuditCopyState.Copying, copier.Status.State);
    }

    // A progress file that cannot be trusted starts the copy from the first
    // entry and says nothing was interrupted: one that is not JSON, one about
    // another server, one with a number below zero, one that does not say which
    // entry the number was, one that is not a sealed file at all. Even when it
    // said an interruption was noted, it is not believed, since it may belong
    // to something else. Tried with each of those, the damaged ones saying
    // interrupted. The risk: a start that believes damaged evidence and writes
    // a note of resuming that nothing supports, or skips entries.
    [Theory]
    [InlineData("corrupt")]
    [InlineData("anotherServer")]
    [InlineData("negative")]
    [InlineData("numberAlone")]
    [InlineData("notSealed")]
    public void AProgressThatCannotBeTrusted_StartsAgainAndSaysNothingWasInterrupted(string how)
    {
        var target = new AuditCopyTarget("localhost", 6514, null);
        switch (how)
        {
            case "notSealed":
                Directory.CreateDirectory(Path.GetDirectoryName(Folder.PathOf(AuditCopyProgress.FileName))!);
                File.WriteAllBytes(Folder.PathOf(AuditCopyProgress.FileName), [1, 2, 3]);
                break;
            default:
                Folder.Write(AuditCopyProgress.FileName, Encoding.UTF8.GetBytes(how switch
                {
                    "corrupt" => "{ not json",
                    "anotherServer" => """{"Destination":"elsewhere:6514","Sequence":5,"Interrupted":true}""",
                    "numberAlone" => """{"Destination":"localhost:6514","Sequence":5,"Interrupted":true}""",
                    _ => """{"Destination":"localhost:6514","Sequence":-1,"Interrupted":true}""",
                }));
                break;
        }

        Assert.Equal(new AuditCopyProgress.Mark(0, Interrupted: false, Newest: null), _progress.Read(target));
    }

    // A server that takes the connection but never completes the handshake is
    // an unreachable server, after the time a connection is given, and not a
    // fault of this machine: the copy says so and keeps trying. Tried with a
    // listener that accepts and says nothing, and a connecting time of 200 ms.
    // The risk: a timeout reported as a local fault, or escaping and stopping
    // the copy.
    [Fact]
    public async Task AServerThatNeverAnswersTheHandshake_IsUnreachable()
    {
        using var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        silent.Start();
        _settings.Save(new AuditCopyTarget("127.0.0.1", ((System.Net.IPEndPoint)silent.LocalEndpoint).Port, null));
        AuditCopier copier = await StartCopierAsync(Quick with { Connecting = TimeSpan.FromMilliseconds(200) });

        await UntilAsync(() => copier.Status.State == AuditCopyState.Lost);

        Assert.Equal(AuditCopyProblem.Unreachable, copier.Status.Problem);
    }

    // A pace whose every wait differs from the others, so the clock's list of
    // waits says which one is a retry.
    private static readonly AuditCopyTiming SteppedTiming = Quick with
    {
        Connecting = TimeSpan.FromSeconds(7),
        Writing = TimeSpan.FromSeconds(9),
        Settling = TimeSpan.FromSeconds(1),
        FirstRetry = TimeSpan.FromSeconds(5),
        LastRetry = TimeSpan.FromSeconds(60),
    };

    private static readonly TimeSpan[] ClampedRetries = [.. new double[] { 5, 10, 10, 40, 60, 60 }.Select(TimeSpan.FromSeconds)];

    private static readonly TimeSpan[] FullPaceRetries = [.. new double[] { 5, 10, 20, 40, 60, 60 }.Select(TimeSpan.FromSeconds)];

    // Starts the copy towards a port nobody listens on, noting a stop at
    // once; gives the copy and that port.
    private async Task<(AuditCopier Copier, int Port)> StartCopierToAGoneServerAsync()
    {
        int port;
        await using (var gone = new SyslogListener())
        {
            port = gone.Port;
        }

        _settings.Save(new AuditCopyTarget("localhost", port, null));
        return (await StartCopierAsync(NotingAtOnce), port);
    }

    // Writes three entries, copies them to the server, stops the copy, then
    // closes the log and deletes its folder.
    private async Task CopyThreeThenDeleteTheLogAsync(SyslogListener server)
    {
        await RecordAsync(3);
        _settings.Save(server.Target);
        AuditCopier first = await StartCopierAsync();
        await UntilCopiedAsync(server, 3);
        await first.StopAsync(Ct);

        _log.Dispose();
        Directory.Delete(AuditDirectory, recursive: true);
    }

    private void UseALogAt(TimeProvider clock)
    {
        _log.Dispose();
        _log = new AuditLog(AuditDirectory, TestSeal.In(_root), clock);
    }

    // A folder where the current month's file would be: the log still reads,
    // but cannot write an entry, until the folder is removed.
    private string BlockTheMonthOf(TimeProvider clock)
    {
        string blocked = Path.Combine(AuditDirectory, $"audit-{clock.GetUtcNow():yyyy-MM}.sealed");
        Directory.CreateDirectory(blocked);
        return blocked;
    }

    // A server that has just been given up: nothing listens on its port.
    private async Task<AuditCopyTarget> SaveARefusingServerAsync()
    {
        int port;
        await using (var gone = new SyslogListener())
        {
            port = gone.Port;
        }

        var target = new AuditCopyTarget("127.0.0.1", port, null);
        _settings.Save(target);
        return target;
    }

    // The wait, in the order they were asked, that is a retry and not one of
    // the connection's own limits.
    private static async Task<TimeSpan> NextRetryAsync(SteppedClock clock, AuditCopyTiming timing, int index)
    {
        TimeSpan found = default;
        await UntilAsync(() =>
        {
            TimeSpan[] retries = [.. clock.Waits.Where(wait => wait != timing.Connecting && wait != timing.Writing && wait != timing.Settling)];
            if (retries.Length <= index)
            {
                return false;
            }

            found = retries[index];
            return true;
        });
        return found;
    }

    private async Task<int> CountAsync(AuditAction action) =>
        (await _log.FindAsync(new AuditQuery(Action: action, Limit: 100), Ct)).Count;

    private async Task UntilCountAsync(AuditAction action, int count)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while ((await _log.FindAsync(new AuditQuery(Action: action, Limit: 100), limit.Token)).Count < count)
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private async Task<AuditCopier> StartCopierAsync(AuditCopyTiming? timing = null, TimeProvider? clock = null, CancellationToken? stop = null)
    {
        var copier = new AuditCopier(_log, _settings, _progress, timing ?? Quick, clock ?? TimeProvider.System, _aliases, NullLogger<AuditCopier>.Instance);
        _copiers.Add(copier);
        await copier.StartAsync(stop ?? Ct);
        return copier;
    }

    private async Task RecordAsync(int times)
    {
        for (int each = 0; each < times; each++)
        {
            await _log.RecordAsync(new AuditRecord(AuditAction.SignedIn, Mario, Detail: "perché"), Ct);
        }
    }

    // The newest entry in the log, as one that was sent.
    private async Task<AuditCopyProgress.Sent> NewestAsync()
    {
        AuditLogLine newest = (await _log.NewTail().ReadAsync(Ct))[^1];
        return new AuditCopyProgress.Sent(newest.Sequence, newest.Hash);
    }

    private string[] ReadLog() =>
        [.. Directory.GetFiles(AuditDirectory, "audit-*.sealed").Order(StringComparer.Ordinal).SelectMany(file => SealedAuditLines.Open(TestSeal.In(_root), file))];

    // This side's note of its progress and the server's receipt come in
    // either order, and a test going on needs both. The status is set after
    // the save. It is asked instead of the progress file, because reading that
    // file over and over would keep the copier from replacing it.
    private async Task UntilCopiedAsync(SyslogListener server, long sequence)
    {
        await UntilAsync(() => _copiers[^1].Status.CopiedThrough == sequence);
        await UntilAsync(() => server.Messages.Count == sequence);
    }

    private async Task UntilNotedAsync(AuditAction action)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while ((await _log.FindAsync(new AuditQuery(Action: action), limit.Token)).Count == 0)
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(10, limit.Token);
        }
    }
}
