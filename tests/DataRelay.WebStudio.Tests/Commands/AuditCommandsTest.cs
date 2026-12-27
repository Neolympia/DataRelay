using System.Net.Sockets;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography;
using System.Text.Json;
using DataRelay.Engine.Logs;
using StationFile = DataRelay.Testing.TestStation;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Aliases;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Audit;
using DataRelay.WebStudio.Tests.AuditCopy;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for the audit log, its copy and the aliases of the
// process logs, against the real studio over its local channel.
public sealed class AuditCommandsTest
{
    private const string Auditor = "Aud";
    private const string Password = "Aud's long enough secret";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The auditor reads the log newest first, filtered as on the page, and
    // a page cut short says on the error stream where the next one starts,
    // leaving what is written out to the entries; an account without the
    // auditor's capability is refused with its own exit code. Tried with
    // the accounts made at the start, filtered by action, then one at a
    // time, and with an integrator. A filter the command applied
    // itself could show what the route would not, and a hint among the
    // entries would be read by a script as one of them.
    [Fact]
    public async Task TheAuditor_ReadsTheLog_FilteredAsOnThePage()
    {
        await using StudioHost host = await AuditorAsync();

        Run created = await RunAsync(host, ["audit", "list", "--action", "AccountCreated", "--account", Auditor], Password);
        Run one = await RunAsync(host, ["audit", "list", "--limit", "1", "--account", Auditor], Password);
        await host.SignedInAsync("Builder", Password, Role.Integrator);
        Run integrator = await RunAsync(host, ["audit", "list", "--account", "Builder"], Password);

        Assert.Equal(ExitCode.Done, created.Exit);
        string[] lines = [.. created.Out.Split(Environment.NewLine).Where(line => line.StartsWith('#'))];
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Contains("  AccountCreated  ", line, StringComparison.Ordinal));
        Assert.Contains(Auditor, lines[0], StringComparison.Ordinal);
        Assert.Single(one.Out.Split(Environment.NewLine), line => line.StartsWith('#'));
        Assert.Contains("--before ", one.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("--before", one.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Forbidden, integrator.Exit);
    }

    // Verifying an intact log exits with 0, and one whose entry was edited
    // with 8, naming the damage and its line, so a check run on a schedule
    // needs no reading of the text. Tried with the log as written and with
    // the first entry's name changed. A verification that exited with 0
    // either way would let a damaged log pass every night unseen.
    [Fact]
    public async Task Verify_ExitsWith8_OnALogNotIntact()
    {
        await using StudioHost host = await AuditorAsync();

        Run intact = await RunAsync(host, ["audit", "verify", "--account", Auditor], Password);
        AlterTheFirstEntry(host);
        Run edited = await RunAsync(host, ["audit", "verify", "--account", Auditor], Password);

        Assert.Equal(ExitCode.Done, intact.Exit);
        Assert.Contains("Every entry is intact", intact.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.NotIntact, edited.Exit);
        Assert.Contains(":1  altered", edited.Out, StringComparison.Ordinal);
    }

    // Verify says where the log starts: from the first entry ever written, or
    // with the older ones no longer there once the oldest are archived away,
    // and says when it holds no entry at all, which is no whole log when
    // entries were written. Risk: an auditor could not tell a log that was cut
    // at its start from a whole one, nor an emptied one from one verified.
    // Tried with the log as written, with its first entry taken away and with
    // the file emptied.
    [Fact]
    public async Task Verify_SaysWhereTheLogStarts_AndWhenItHoldsNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        HttpClient admin = await host.AdminAsync();
        string keyFile = Path.Combine(host.Data, "auditor.key");
        await File.WriteAllTextAsync(keyFile, (await StudioHost.NewServiceKeyAsync(admin, "Checker", "Auditor")).GetProperty("key").GetString(), Ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        string file = Directory.GetFiles(host.AuditDirectory, "audit-*.sealed").Single();
        string[] lines = SealedAuditLines.Open(host.Seal, file);

        Run whole = await RunAsync(host, ["audit", "verify", "--key-file", keyFile]);
        SealedAuditLines.Write(host.Seal, file, lines[1..]);
        Run archived = await RunAsync(host, ["audit", "verify", "--key-file", keyFile]);
        SealedAuditLines.Write(host.Seal, file, []);
        Run empty = await RunAsync(host, ["audit", "verify", "--key-file", keyFile]);

        Assert.Contains($"#1 to #{lines.Length}: from the first ever written.", whole.Out, StringComparison.Ordinal);
        Assert.Contains($"#2 to #{lines.Length}: the older ones are no longer here.", archived.Out, StringComparison.Ordinal);
        Assert.Equal(
            (ExitCode.NotIntact, $"The audit log holds no entry.{Environment.NewLine}{Path.GetFileName(file)}:1  the newest entries, from here on, were removed{Environment.NewLine}"),
            (empty.Exit, empty.Out));
    }

    // An entry whose text was altered is listed with a line saying it is not
    // intact right below it, and no other entry has one. Risk: a person
    // reading the log would take an entry that no longer matches its hash
    // for a true one. Tried with the first of the entries altered, as the
    // check of the log's hash finds it.
    [Fact]
    public async Task List_MarksTheEntryThatWasAltered_AndOnlyIt()
    {
        await using StudioHost host = await AuditorAsync();
        AlterTheFirstEntry(host);

        Run listed = await RunAsync(host, ["audit", "list", "--account", Auditor], Password);

        string[] written = listed.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        int altered = Array.FindIndex(written, line => line.StartsWith("#1  ", StringComparison.Ordinal));
        Assert.StartsWith("  NOT INTACT", written[altered + 1], StringComparison.Ordinal);
        Assert.Single(written, line => line.Contains("NOT INTACT", StringComparison.Ordinal));
    }

    // An entry is written with its target, who did it and how (the actor's
    // name, the way in and its address), the reason given, each change as the
    // field with what it was and what it became, its detail and the entry it
    // answers. Risk: an auditor reading the terminal's list would miss who
    // changed which station, from where and why, which is what the log is for.
    // Tried with a station applied with a reason, whose entry has changes and
    // a detail, and an entry that answers another, from another address.
    [Fact]
    public async Task List_SaysWhoChangedWhat_FromWhere_AndWhy()
    {
        await using StudioHost host = await AuditorAsync();
        host.SealStation("line1", StationFile.Json());
        await RunAsync(host, ["credentials", "set", "plant", "--account", StudioHost.AdminName], StudioHost.AdminPassword, "sql01;Plant;dr;secret");
        await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "commissioning", "--account", StudioHost.AdminName], StudioHost.AdminPassword);

        long asked = Assert.Single(await host.Audit.FindAsync(new AuditQuery(Action: AuditAction.StationApplied), Ct)).Sequence;
        await host.Audit.RecordAsync(new AuditRecord(AuditAction.StringLengthAnswered, new AuditActor(StudioHost.AdminName, AuditActor.Session, "10.0.0.7"), "line1", Detail: "found 80", Refers: asked), Ct);

        Run listed = await RunAsync(host, ["audit", "list", "--account", Auditor], Password);

        string[] written = listed.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        int applied = Array.FindIndex(written, line => line.Contains("  StationApplied  ", StringComparison.Ordinal));
        int answered = Array.FindIndex(written, line => line.Contains("  StringLengthAnswered  ", StringComparison.Ordinal));
        Assert.Matches(@"^#\d+  \S+ \S+ \S+  StationApplied  Admin \(session, local channel, [^)]+\)  line1$", written[applied]);
        Assert.Equal("  reason: commissioning", written[applied + 1]);
        Assert.Equal("  Name: - -> \"Line1\"", written[applied + 2]);
        Assert.Contains("  Transactions[\"T\"]: - -> ", written[applied + 7], StringComparison.Ordinal);
        Assert.Contains("dbo.T", written[applied + 8], StringComparison.Ordinal);
        Assert.EndsWith("  StringLengthAnswered  Admin (session, 10.0.0.7)  line1", written[answered], StringComparison.Ordinal);
        Assert.Equal(["  found 80", $"  answers #{asked}"], written[(answered + 1)..(answered + 3)]);
    }

    // What somebody else wrote in an answer is one value on the line it is
    // written on: a line's end or an escape in it is shown as its code, and
    // with --json it stays as the route sent it. Tried with a reason. Risk: a
    // reason, a name or a certificate making up a line of the log, or wiping
    // one, on the screen of whoever reads it.
    [Fact]
    public async Task List_ShowsWhatWouldActOnTheTerminal()
    {
        await using StudioHost host = await AuditorAsync();
        await host.Audit.RecordAsync(new AuditRecord(AuditAction.StationApplied, new AuditActor("Ann", AuditActor.Session, "10.0.0.7"), "line1", Reason: "ok\n#99 forged\u001b[1A\u202e"), Ct);

        Run listed = await RunAsync(host, ["audit", "list", "--account", Auditor], Password);
        Run json = await RunAsync(host, ["audit", "list", "--json", "--account", Auditor], Password);

        Assert.Contains("  reason: ok\\n#99 forged\\u001B[1A\\u202E" + Environment.NewLine, listed.Out, StringComparison.Ordinal);
        using JsonDocument sent = JsonDocument.Parse(json.Out);
        Assert.Contains(sent.RootElement.GetProperty("entries").EnumerateArray(), found =>
            found.GetProperty("entry").TryGetProperty("reason", out JsonElement reason) && reason.GetString() == "ok\n#99 forged\u001b[1A\u202e");
    }

    // The copy is set to a server with its certificate read from a file,
    // shown with that certificate's fingerprint, and stopped; set without
    // --port it goes to syslog over TLS's own port, the one the page
    // proposes. A certificate file that is not there is refused before
    // anything is asked, and PEM text whose certificate does not read with
    // the route's own refusal. A certificate pasted into the arguments would be no
    // worse, but a missing file found after the password was typed wastes
    // it, and a port the command chose apart from the page would make the
    // two set different servers.
    [Fact]
    public async Task TheCopy_IsSetShownAndStopped()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await using var server = new SyslogListener();
        string pem = Path.Combine(host.Data, "syslog.pem");
        string garbage = Path.Combine(host.Data, "garbage.pem");
        await File.WriteAllTextAsync(pem, server.CertificatePem, Ct);
        await File.WriteAllTextAsync(garbage, "-----BEGIN CERTIFICATE-----\nnot one\n-----END CERTIFICATE-----\n", Ct);
        using X509Certificate2 certificate = X509Certificate2.CreateFromPem(server.CertificatePem);
        string fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        string[] admin = ["--account", StudioHost.AdminName];

        Run set = await RunAsync(host, ["audit-copy", "set", "localhost", "--port", $"{server.Port}", "--trust", pem, .. admin], StudioHost.AdminPassword);
        Run shown = await RunAsync(host, ["audit-copy", "show", .. admin], StudioHost.AdminPassword);
        Run usual = await RunAsync(host, ["audit-copy", "set", "syslog.plant", .. admin], StudioHost.AdminPassword);
        Run missing = await RunAsync(host, ["audit-copy", "set", "localhost", "--trust", Path.Combine(host.Data, "none.pem"), .. admin], StudioHost.AdminPassword);
        Run refused = await RunAsync(host, ["audit-copy", "set", "localhost", "--trust", garbage, .. admin], StudioHost.AdminPassword);
        Run stopped = await RunAsync(host, ["audit-copy", "stop", .. admin], StudioHost.AdminPassword);
        Run off = await RunAsync(host, ["audit-copy", "show", .. admin], StudioHost.AdminPassword);

        Assert.Equal(ExitCode.Done, set.Exit);
        Assert.Contains($"Copied to localhost:{server.Port}", shown.Out, StringComparison.Ordinal);
        Assert.Contains($"SHA-256 {fingerprint}", shown.Out, StringComparison.Ordinal);
        Assert.Contains("Copied to syslog.plant:6514, trusting the computer's authorities", usual.Out, StringComparison.Ordinal);
        Assert.Equal((ExitCode.Refused, 0), (missing.Exit, missing.Asked));
        Assert.Equal(ExitCode.Declined, refused.Exit);
        Assert.Contains("not PEM text", refused.Error, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Done, stopped.Exit);
        Assert.Contains("not copied", off.Out, StringComparison.Ordinal);
    }

    // audit-copy show says whether the copy trusts the certificates given
    // alone or the computer's authorities, how far the server has the log
    // (the number of the last entry it has) and, once the copy is lost, why:
    // the server does not answer, or its certificate is not trusted. Risk: a
    // person could not tell that the log is no longer reaching the server, or
    // what to fix, and would take a copy that trusts anybody's certificate
    // for one that trusts only the one given. Tried with a server whose
    // certificate is given, the same server with no certificate given, and a
    // port nothing listens on.
    [Fact]
    public async Task TheCopy_SaysWhatItTrusts_HowFarItHasCome_AndWhyItWasLost()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await using var server = new SyslogListener();
        string pem = Path.Combine(host.Data, "syslog.pem");
        await File.WriteAllTextAsync(pem, server.CertificatePem, Ct);
        int nobody;
        using (var closed = new TcpListener(IPAddress.Loopback, 0))
        {
            closed.Start();
            nobody = ((IPEndPoint)closed.LocalEndpoint).Port;
        }

        async Task<string> ShownWhenAsync(Func<string, bool> holds)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                Run shown = await RunAsync(host, ["audit-copy", "show", "--account", StudioHost.AdminName], StudioHost.AdminPassword);
                if (holds(shown.Out))
                {
                    return shown.Out;
                }

                Assert.True(DateTime.UtcNow < deadline, $"The copy never said it: {shown.Out}");
                await Task.Delay(100, Ct);
            }
        }

        await RunAsync(host, ["audit-copy", "set", "localhost", "--port", $"{server.Port}", "--trust", pem, "--account", StudioHost.AdminName], StudioHost.AdminPassword);
        string copying = await ShownWhenAsync(shown => System.Text.RegularExpressions.Regex.IsMatch(shown, @"; entries sent through #[1-9]"));
        await RunAsync(host, ["audit-copy", "set", "localhost", "--port", $"{server.Port}", "--account", StudioHost.AdminName], StudioHost.AdminPassword);
        string untrusted = await ShownWhenAsync(shown => shown.Contains("Lost", StringComparison.Ordinal));
        await RunAsync(host, ["audit-copy", "set", "localhost", "--port", $"{nobody}", "--trust", pem, "--account", StudioHost.AdminName], StudioHost.AdminPassword);
        string unreachable = await ShownWhenAsync(shown => shown.Contains("Lost", StringComparison.Ordinal));

        Assert.Contains("trusting these certificates alone", copying, StringComparison.Ordinal);
        Assert.Contains("Copying; entries sent through #", copying, StringComparison.Ordinal);
        Assert.Contains("trusting the computer's authorities", untrusted, StringComparison.Ordinal);
        Assert.Contains(": the server's certificate is not trusted, or names another host;", untrusted, StringComparison.Ordinal);
        Assert.Contains(": the server does not answer;", unreachable, StringComparison.Ordinal);
    }

    // Log lines from the input come back with each alias's value beside it,
    // in order, and every part sent is recorded in the audit log; an input
    // larger than the route takes at once is sent in parts, each within it,
    // and comes back whole. Tried with three lines, and with more than two
    // megabytes of lines, each naming the station. Lines sent all at once
    // past the route's limit would be refused, so a journal could only be
    // told back by hand, a piece at a time.
    [Fact]
    public async Task LogLines_AreToldBack_ThroughTheRoute_InParts()
    {
        await using StudioHost host = await AuditorAsync();
        string alias = KnowThePlant(host);
        string told = $"{alias} (Pressa linea 4)";
        string[] many = [.. Enumerable.Range(0, 40_000).Select(number => $"{number:D6} station {alias} ran its transaction again")];

        Run few = await RunWithInputAsync(host, $"one {alias}\ntwo\nthree {alias}\n", ["aliases", "--account", Auditor], Password);
        Run large = await RunWithInputAsync(host, string.Join('\n', many), ["aliases", "--account", Auditor], Password);
        IReadOnlyList<AuditFound> recorded = (await host.Audit.FindPageAsync(new AuditQuery(Action: AuditAction.LogsTranslated), Ct)).Entries;

        Assert.Equal(ExitCode.Done, few.Exit);
        Assert.Equal(string.Join(Environment.NewLine, [$"one {told}", "two", $"three {told}", ""]), few.Out);
        Assert.Equal(ExitCode.Done, large.Exit);
        Assert.Equal(many.Select(line => line.Replace(alias, told, StringComparison.Ordinal)), large.Out.Split(Environment.NewLine)[..^1]);
        Assert.True(recorded.Count >= 3, $"{recorded.Count} translations recorded.");
    }

    // The lines of a log file named come back from the file and not from the
    // input, which is left unread, and an input with no line at all gives an
    // empty answer, the exit code of done and nothing recorded. A file named
    // that was ignored would tell back the wrong lines; an empty input that
    // failed the command would make a pipe that happens to carry no lines
    // look like a fault.
    [Fact]
    public async Task ALogFile_IsToldBackInPlaceOfTheInput_AndNothingToTellMakesNoRequest()
    {
        await using StudioHost host = await AuditorAsync();
        string alias = KnowThePlant(host);
        string file = Path.Combine(host.Data, "journal.log");
        await File.WriteAllTextAsync(file, $"from the file {alias}\n", Ct);

        Run named = await RunWithInputAsync(host, "from the input\n", ["aliases", file, "--account", Auditor], Password);
        Run empty = await RunWithInputAsync(host, "", ["aliases", "--account", Auditor], Password);
        IReadOnlyList<AuditFound> recorded = (await host.Audit.FindPageAsync(new AuditQuery(Action: AuditAction.LogsTranslated), Ct)).Entries;

        Assert.Equal(ExitCode.Done, named.Exit);
        Assert.Equal($"from the file {alias} (Pressa linea 4){Environment.NewLine}", named.Out);
        Assert.Equal((ExitCode.Done, ""), (empty.Exit, empty.Out));
        Assert.Single(recorded);
    }

    // A line is refused, with the code of an input that cannot be used, when
    // it cannot go in one part, and goes when it just can: tried with a line
    // that fills a part to its last byte, and one byte more. The refusal is
    // made before it is sent, since the route would refuse the whole body and
    // the person would not learn which line was too long.
    [Fact]
    public async Task ALineThatFillsAPartExactly_GoesAndOneByteMoreIsRefused()
    {
        await using StudioHost host = await AuditorAsync();
        host.Service<LogAliases>().Begin(host.Seal, LogAliases.SealedIn(host.Data, host.Seal));
        int part = AliasesEndpoints.MaxBodyBytes - 1024;

        Run fits = await RunWithInputAsync(host, new string('a', part - 4), ["aliases", "--account", Auditor], Password);
        Run toolong = await RunWithInputAsync(host, new string('a', part - 3), ["aliases", "--account", Auditor], Password);

        Assert.Equal(ExitCode.Done, fits.Exit);
        Assert.Equal((ExitCode.Refused, 1), (toolong.Exit, toolong.Asked));
        Assert.Contains("longer than DataRelay tells back at once", toolong.Error, StringComparison.Ordinal);
    }

    // Lines that fill a part exactly are sent as one part, and lines that
    // together go past it as two, each within what the route takes: tried with
    // two lines that fill a part to its last byte, which make one request
    // recorded, and two lines of more than half a part each, which make two and
    // come back whole. Splitting early would send more requests than needed;
    // not splitting would send a body the route refuses.
    [Fact]
    public async Task LinesFillingAPartExactly_AreOnePart_AndLinesPastIt_AreTwo()
    {
        await using StudioHost host = await AuditorAsync();
        string alias = KnowThePlant(host);
        int part = AliasesEndpoints.MaxBodyBytes - 1024;
        string First(int length) => alias + ' ' + new string('a', length - alias.Length - 1);
        string Second(int length) => alias + ' ' + new string('b', length - alias.Length - 1);

        Run exact = await RunWithInputAsync(host, $"{First(1000)}\n{Second(part - 8 - 1000)}\n", ["aliases", "--account", Auditor], Password);
        int afterExact = (await host.Audit.FindPageAsync(new AuditQuery(Action: AuditAction.LogsTranslated), Ct)).Entries.Count;
        Run past = await RunWithInputAsync(host, $"{First(part * 3 / 5)}\n{Second(part * 3 / 5)}\n", ["aliases", "--account", Auditor], Password);
        int afterPast = (await host.Audit.FindPageAsync(new AuditQuery(Action: AuditAction.LogsTranslated), Ct)).Entries.Count;

        Assert.Equal(ExitCode.Done, exact.Exit);
        Assert.Equal(1, afterExact);
        Assert.Equal(ExitCode.Done, past.Exit);
        Assert.Equal(3, afterPast);
        Assert.Contains("(Pressa linea 4)", past.Out, StringComparison.Ordinal);
    }

    // A log file named that is not there is refused before anything is
    // asked: a password typed for a file that cannot be read is typed for
    // nothing.
    [Fact]
    public async Task AMissingLogFile_IsRefusedBeforeTheSignIn()
    {
        await using StudioHost host = await AuditorAsync();

        Run missing = await RunAsync(host, ["aliases", Path.Combine(host.Data, "none.log"), "--account", Auditor], Password);

        Assert.Equal((ExitCode.Refused, 0), (missing.Exit, missing.Asked));
        Assert.Contains("does not exist", missing.Error, StringComparison.Ordinal);
    }

    // Teaches the host's aliases one plant name and returns its alias.
    private static string KnowThePlant(StudioHost host)
    {
        LogAliases aliases = host.Service<LogAliases>();
        aliases.Begin(host.Seal, LogAliases.SealedIn(host.Data, host.Seal));
        aliases.Know("Pressa linea 4");
        return aliases.AliasOf("Pressa linea 4");
    }

    // Rewrites the first entry of the log's file so it no longer matches its hash.
    private static void AlterTheFirstEntry(StudioHost host)
    {
        string file = Directory.GetFiles(host.AuditDirectory, "audit-*.sealed").Single();
        string[] lines = SealedAuditLines.Open(host.Seal, file);
        lines[0] = lines[0].Replace(StudioHost.AdminName, "Nobody", StringComparison.Ordinal);
        SealedAuditLines.Write(host.Seal, file, lines);
    }

    private static async Task<StudioHost> AuditorAsync()
    {
        StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync(Auditor, Password, Role.Auditor);
        return host;
    }
}
