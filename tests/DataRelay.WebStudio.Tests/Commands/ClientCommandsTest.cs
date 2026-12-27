using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands against the real studio over its local channel,
// read from a command line as the program reads it.
public sealed class ClientCommandsTest
{
    private const string Password = "a long enough secret";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // setup makes the first account from the channel without the log's
    // one-time code, as the route allows this computer, with the password
    // asked twice; the account then signs in. Otherwise a fresh installation
    // run with --no-web would have no way to its first account.
    [Fact]
    public async Task Setup_FromTheChannel_MakesTheFirstAccount_WithoutACode()
    {
        await using StudioHost host = await StudioHost.StartAsync(web: false);

        Run setup = await RunAsync(host, ["setup", "--account", "Elena"], Password, Password);
        Run state = await RunAsync(host, ["state", "--account", "Elena"], Password);

        Assert.Equal((ExitCode.Done, "Elena is DataRelay's first account." + Environment.NewLine), (setup.Exit, setup.Out));
        Assert.Equal(ExitCode.Done, state.Exit);
    }

    // An account and a key file together are refused as a mistake in the
    // command line with the usage's exit code and a message naming both
    // options, before anything is asked or sent: a command signs in one way
    // only. Left to go on, it would sign in with whichever it tried first and
    // never tell the other was given.
    [Fact]
    public async Task AnAccountAndAKeyFile_AreNotGivenTogether()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run both = await RunAsync(host, ["state", "--account", StudioHost.AdminName, "--key-file", "any.key"]);

        Assert.Equal((ExitCode.Refused, 0), (both.Exit, both.Asked));
        Assert.Contains("Give --account or --key-file, not both.", both.Error, StringComparison.Ordinal);
    }

    // A new password typed twice differently makes nothing, and says so with
    // the usage's code: a slip of the finger must not become the only
    // administrator's password.
    [Fact]
    public async Task Setup_WithTwoDifferentPasswords_MakesNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run setup = await RunAsync(host, ["setup", "--account", "Elena"], Password, Password + "!");

        Assert.Equal(ExitCode.Refused, setup.Exit);
        Assert.Empty(host.Users.All);
    }

    // A command signs in for itself and closes its session when it ends:
    // nothing of it outlives the command, and the audit log tells both.
    [Fact]
    public async Task ACommand_SignsIn_AndOutAgain()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        Run state = await RunAsync(host, ["state", "--account", StudioHost.AdminName], StudioHost.AdminPassword);

        AuditAction[] actions = [.. (await host.Audit.FindAsync(new AuditQuery(), Ct)).Reverse().Select(entry => entry.Action)];
        Assert.Equal(ExitCode.Done, state.Exit);
        Assert.Equal([AuditAction.AccountCreated, AuditAction.SignedIn, AuditAction.SignedOut], actions);
    }

    // The account setup makes has a session for the command, which is closed
    // when it ends, as for any other command: the audit log says the account
    // was made, and then signed out, in this order. Risk: a session left
    // open by the first account's command would outlive it with no one
    // holding it.
    [Fact]
    public async Task Setup_SignsTheNewAccountOut_WhenItEnds()
    {
        await using StudioHost host = await StudioHost.StartAsync(web: false);

        Run setup = await RunAsync(host, ["setup", "--account", "Elena"], Password, Password);

        AuditAction[] actions = [.. (await host.Audit.FindAsync(new AuditQuery(), Ct)).Reverse().Select(entry => entry.Action)];
        Assert.Equal(ExitCode.Done, setup.Exit);
        Assert.Equal([AuditAction.AccountCreated, AuditAction.SignedOut], actions);
    }

    // state without --json writes, for each station, its line (name, status,
    // address), its last connection error, each warning of its PLC with its
    // values, and for each transaction its line with its runs and failures
    // and the last error it ended with. Risk: a person at a terminal, or a
    // script reading the text, would not see that a station cannot reach its
    // PLC or that its transactions fail, and why. Tried with a station
    // applied whose PLC never answers, and its connection error, a warning
    // and a failed run put in by hand.
    [Fact]
    public async Task State_InWords_SaysEachStationAndItsFailures()
    {
        await using StudioHost host = await StudioHost.StartAsync(catalog: TestCatalog.With(protocol => new TestRunningProtocol(protocol, new SilentPlc())));
        HttpClient admin = await host.AdminAsync();
        host.SealStation("line1", DataRelay.Testing.TestStation.Json());
        await RunAsync(host, ["credentials", "set", "plant", "--account", StudioHost.AdminName], StudioHost.AdminPassword, "sql01;Plant;dr;secret");
        Run applied = await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "commissioning", "--account", StudioHost.AdminName], StudioHost.AdminPassword);
        string keyFile = Path.Combine(host.Data, "reader.key");
        await File.WriteAllTextAsync(keyFile, (await StudioHost.NewServiceKeyAsync(admin, "Reader")).GetProperty("key").GetString(), Ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        // Put in once the runner has said it is connecting, which it then
        // never says again: a retry would clear the warning.
        EngineState engine = host.Service<EngineState>();
        await Eventually.TrueAsync(() => engine.Snapshot().Stations.Any(station => station.Status == StationStatus.Connecting));
        IStationObserver observer = engine.ForStation(StationParser.Parse(TestStation.Config("Line1"), TestCatalog.Instance).Station!);
        observer.Disconnected("Switched off for maintenance");
        observer.Warned(new PlcWarning("warning.test", new Dictionary<string, object> { ["count"] = 3 }));
        observer.RunStarted("T");
        observer.RunFailed("T", TimeSpan.FromMilliseconds(12), "E20001 Deadlock victim");

        Run state = await RunAsync(host, ["state", "--key-file", keyFile]);

        string[] lines = state.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.True(applied.Exit == ExitCode.Done, applied.Error);
        Assert.Equal(ExitCode.Done, state.Exit);
        Assert.StartsWith("Line1  ", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("  test://plc", lines[0], StringComparison.Ordinal);
        Assert.Equal("  Last connection error: Switched off for maintenance", lines[1]);
        Assert.Equal("  Warning: warning.test (count 3)", lines[2]);
        Assert.StartsWith("  TX T  dbo.T  runs 1  failures 1", lines[3], StringComparison.Ordinal);
        Assert.Equal("     Last error: E20001 Deadlock victim", lines[4]);
        Assert.Equal(5, lines.Length);
    }

    // state --watch clears the screen before each state it writes only when
    // what it writes shows on a terminal's screen and is text: a file or a
    // pipe, and every --json line, get the states one after the other with no
    // control characters. Risk: escape sequences in a log or in the JSON a
    // script reads would break it, and a screen never cleared would pile the
    // states up. Tried with text on a file, JSON on a screen, and text on a
    // screen.
    [Fact]
    public async Task Watch_ClearsOnlyAScreenInText()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        async Task<Run> WatchedAsync(bool screen, params string[] options)
        {
            using var stop = new CancellationTokenSource();
            Secret? StopOnPassword(string _)
            {
                stop.CancelAfter(TimeSpan.FromSeconds(1));
                return new Secret(StudioHost.AdminPassword);
            }

            return await RunAsync(host.Channel.Address, ["state", "--watch", "--account", StudioHost.AdminName, .. options], StopOnPassword, stop.Token, screen: screen);
        }

        Run inAFile = await WatchedAsync(screen: false);
        Run jsonOnAScreen = await WatchedAsync(screen: true, "--json");
        Run onAScreen = await WatchedAsync(screen: true);

        Assert.DoesNotContain("\e[2J", inAFile.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("\e[2J", jsonOnAScreen.Out, StringComparison.Ordinal);
        Assert.StartsWith("\e[2J\e[H", onAScreen.Out, StringComparison.Ordinal);
        Assert.Contains("No station runs.", inAFile.Out, StringComparison.Ordinal);
    }

    // --json writes the route's answer as the route sent it, so a script
    // reads exactly what the page reads.
    [Fact]
    public async Task Json_WritesTheRoutesAnswer()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        Run configuration = await RunAsync(host, ["configuration", "--json", "--account", StudioHost.AdminName], StudioHost.AdminPassword);

        using JsonDocument answer = JsonDocument.Parse(configuration.Out);
        Assert.Equal(host.Stations, answer.RootElement.GetProperty("path").GetString());
        Assert.Equal(0, answer.RootElement.GetProperty("problems").GetArrayLength());
    }

    // Each way a route says no has its exit code and the route's own
    // message: a wrong password, roles that do not allow it, a refusal. A
    // script tells them apart without reading the text; a first account
    // that already exists is said before any password is asked for nothing.
    [Fact]
    public async Task EachRefusal_HasItsExitCode_AndTheRoutesMessage()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync("Anna", Password, Role.Auditor);

        Run wrong = await RunAsync(host, ["state", "--account", StudioHost.AdminName], "not the password");
        Run forbidden = await RunAsync(host, ["state", "--account", "Anna"], Password);
        Run declined = await RunAsync(host, ["setup", "--account", "Elena"], Password, Password);

        Assert.Equal(ExitCode.NotSignedIn, wrong.Exit);
        Assert.Equal(ExitCode.Forbidden, forbidden.Exit);
        Assert.Equal((ExitCode.Declined, "The first account already exists." + Environment.NewLine, 0), (declined.Exit, declined.Error, declined.Asked));
    }

    // Before the first account exists, a command that signs in says how to
    // make it instead of asking for a password nobody has.
    [Fact]
    public async Task BeforeTheFirstAccount_ACommandPointsToSetup()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run state = await RunAsync(host, ["state"]);

        Assert.Equal(ExitCode.Declined, state.Exit);
        Assert.Contains("DataRelay setup", state.Error, StringComparison.Ordinal);
        Assert.Equal(0, state.Asked);
    }

    // Without DataRelay on the channel of the data folder, a command ends
    // with its own code before asking anything, so no password is typed for
    // nothing, or for whatever might answer later.
    [Fact]
    public async Task WithoutDataRelay_ACommandAsksNothing()
    {
        string nowhere = Path.Combine(Path.GetTempPath(), "DataRelayNoChannel", Guid.NewGuid().ToString("N"));

        Run state = await RunAsync(ChannelAddress.Of(nowhere), ["state"]);

        Assert.Equal(ExitCode.Unreachable, state.Exit);
        Assert.Equal(0, state.Asked);
    }

    // A service account's key read from a private file signs a command in
    // with no question asked, for scripts that run unattended.
    [Fact]
    public async Task AKeyFile_SignsIn_WithoutQuestions()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        JsonElement created = await StudioHost.NewServiceKeyAsync(await host.AdminAsync(), "Scada");
        string keyFile = Path.Combine(host.Data, "scada.key");
        await File.WriteAllTextAsync(keyFile, created.GetProperty("key").GetString(), Ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Run state = await RunAsync(host, ["state", "--json", "--key-file", keyFile]);

        Assert.Equal((ExitCode.Done, 0), (state.Exit, state.Asked));
        Assert.Contains("\"stations\"", state.Out, StringComparison.Ordinal);
    }

    // A command stopped with Ctrl+C ends with its own code, so a script
    // never takes it for one that was done; state --watch, which runs until
    // Ctrl+C, ends as asked.
    [Fact]
    public async Task CtrlC_IsAnInterruption_ButEndsAWatch()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        using var stop = new CancellationTokenSource();
        Secret? StopOnPassword(string _)
        {
            stop.CancelAfter(TimeSpan.FromSeconds(2));
            return new Secret(StudioHost.AdminPassword);
        }

        Run watched = await RunAsync(host.Channel.Address, ["state", "--watch", "--json", "--account", StudioHost.AdminName], StopOnPassword, stop.Token);
        Run interrupted = await RunAsync(host.Channel.Address, ["state", "--account", StudioHost.AdminName], _ => new Secret(StudioHost.AdminPassword), new CancellationToken(canceled: true));

        Assert.Equal(ExitCode.Done, watched.Exit);
        Assert.Contains("\"stations\"", watched.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Interrupted, interrupted.Exit);
    }
}
