using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Unlock;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for accounts, keys, one's own password and the key
// passwords, against the real studio over its local channel.
public sealed class AccountCommandsTest
{
    private const string Password = "Anna's long enough secret";
    private const string Admin = StudioHost.AdminName;
    private const string AdminPassword = StudioHost.AdminPassword;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // An owner adds a person's account with the role and grant named and a
    // password asked twice, the list shows it with them, its role and grants
    // are replaced, and it is removed; the person signs in with that password
    // meanwhile. Without these a terminal could not manage who may do what
    // where the page cannot be opened.
    [Fact]
    public async Task AnAccount_IsAdded_Listed_GivenAccess_AndRemoved()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        Run added = await RunAsync(host, ["accounts", "add", "Anna", "--role", "Operator", "--grant", "TakeSnapshots", "--account", Admin], AdminPassword, Password, Password);
        Run listed = await RunAsync(host, ["accounts", "list", "--account", Admin], AdminPassword);
        Run signedIn = await RunAsync(host, ["state", "--account", "Anna"], Password);
        Run access = await RunAsync(host, ["accounts", "access", "Anna", "--role", "Observer", "--account", Admin], AdminPassword);
        Run removed = await RunAsync(host, ["accounts", "remove", "Anna", "--account", Admin], AdminPassword);

        Assert.Equal((ExitCode.Done, $"Anna  Operator, TakeSnapshots{Environment.NewLine}"), (added.Exit, added.Out));
        Assert.Contains($"Anna  Operator, TakeSnapshots{Environment.NewLine}", listed.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Done, signedIn.Exit);
        Assert.Equal($"Anna  Observer{Environment.NewLine}", access.Out);
        Assert.Equal((ExitCode.Done, $"Anna is removed.{Environment.NewLine}"), (removed.Exit, removed.Out));
        Assert.Null(host.Users.Find("Anna"));
    }

    // A person's account named with no role is refused by the route, with
    // its own message, and nothing is made: the command leaves to the route
    // what an account needs, so the terminal and the page cannot differ.
    [Fact]
    public async Task AnAccountWithNoRole_IsRefusedByTheRoute()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        Run added = await RunAsync(host, ["accounts", "add", "Anna", "--account", Admin], AdminPassword, Password, Password);

        Assert.Equal(ExitCode.Declined, added.Exit);
        Assert.NotEqual("", added.Error.Trim());
        Assert.Null(host.Users.Find("Anna"));
    }

    // An administrator sets another person's password, asked twice: the
    // person then signs in with the new one, not the old. Otherwise a
    // forgotten password could be reset only from the page.
    [Fact]
    public async Task AnotherPersonsPassword_IsSet()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync("Anna", Password, Role.Operator);
        const string Chosen = "Anna's new long password";

        Run set = await RunAsync(host, ["accounts", "password", "Anna", "--account", Admin], AdminPassword, Chosen, Chosen);
        Run old = await RunAsync(host, ["state", "--account", "Anna"], Password);
        Run renewed = await RunAsync(host, ["state", "--account", "Anna"], Chosen);

        Assert.Equal(ExitCode.Done, set.Exit);
        Assert.Equal(ExitCode.NotSignedIn, old.Exit);
        Assert.Equal(ExitCode.Done, renewed.Exit);
    }

    // A service account's key made with --file lands in a new file that
    // --key-file accepts as private, and only there: the answer names the
    // file, never the key; once revoked, the key signs nothing in. A key
    // file that could not be used with --key-file would push people to
    // copy the key by hand into one others read; a key left working after
    // its revocation would keep a retired system in.
    [Fact]
    public async Task AKeyMadeIntoAFile_SignsIn_UntilRevoked()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        string file = await ServiceAsync(host);

        Run made = await RunAsync(host, ["keys", "add", "Scada", "--label", "line 3", "--file", file, "--account", Admin], AdminPassword);
        Run used = await RunAsync(host, ["state", "--key-file", file]);
        string id = Assert.Single(host.Users.Find("Scada")!.Keys!).Id;
        Run revoked = await RunAsync(host, ["keys", "revoke", "Scada", id, "--account", Admin], AdminPassword);
        Run refused = await RunAsync(host, ["state", "--key-file", file]);

        Assert.Equal(ExitCode.Done, made.Exit);
        Assert.DoesNotContain((await File.ReadAllTextAsync(file, Ct)).Trim(), made.Out, StringComparison.Ordinal);
        Assert.Null(WebStudio.Commands.KeyFile.WhoElseReads(file));
        Assert.Equal((ExitCode.Done, 0), (used.Exit, used.Asked));
        Assert.Equal(ExitCode.Done, revoked.Exit);
        Assert.Equal(ExitCode.NotSignedIn, refused.Exit);
    }

    // A key file is made before the key, and a file already there is
    // refused without a key being made: a key made but impossible to keep
    // would lie unused but valid, and replacing the file could throw away
    // another key in use.
    [Fact]
    public async Task AKeyIntoAFileAlreadyThere_IsNotMade()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        string file = await ServiceAsync(host);
        await File.WriteAllTextAsync(file, "another key", Ct);

        Run made = await RunAsync(host, ["keys", "add", "Scada", "--file", file, "--account", Admin], AdminPassword);

        Assert.Equal(ExitCode.Refused, made.Exit);
        Assert.Equal("another key", await File.ReadAllTextAsync(file, Ct));
        Assert.Empty(host.Users.Find("Scada")!.Keys ?? []);
    }

    // A key file made for a key the route then refuses, here for a person's
    // account, which holds no keys, is taken away again, with the route's
    // refusal said. Left there, an empty file would stand where a key was
    // expected and refuse the next try for a file already there.
    [Fact]
    public async Task AKeyFileForARefusedKey_IsTakenAway()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        string file = await ServiceAsync(host);

        Run made = await RunAsync(host, ["keys", "add", Admin, "--file", file, "--account", Admin], AdminPassword);

        Assert.Equal(ExitCode.Declined, made.Exit);
        Assert.NotEqual("", made.Error.Trim());
        Assert.False(File.Exists(file));
    }

    // One's own password changes with the password that signed the command
    // in as the current one, then the new one asked twice: three questions,
    // no more. The old password no longer signs in, the new one does. Asking
    // the current password again would add nothing the route does not
    // already check, since it was typed in this very command.
    [Fact]
    public async Task OnesOwnPassword_Changes_WithTheOneThatSignedIn()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync("Anna", Password, Role.Operator);
        const string Chosen = "Anna's new long password";

        Run changed = await RunAsync(host, ["password", "--account", "Anna"], Password, Chosen, Chosen);
        Run old = await RunAsync(host, ["state", "--account", "Anna"], Password);
        Run renewed = await RunAsync(host, ["state", "--account", "Anna"], Chosen);

        Assert.Equal((ExitCode.Done, 3), (changed.Exit, changed.Asked));
        Assert.Equal(ExitCode.NotSignedIn, old.Exit);
        Assert.Equal(ExitCode.Done, renewed.Exit);
    }

    // The key passwords are turned on and off from the channel with the
    // administrator's own password, the one that signed in, and the status
    // says each time where they stand, in words too: while on, that the key
    // is kept under the administrators' passwords and that the change can be
    // made from here; while off, the system's protection. The channel is
    // this computer, where the route allows the change; without these a
    // service run with --no-web could not take that protection or give it
    // back, and a person could not read where the key stands.
    [Fact]
    public async Task TheKeyPasswords_TurnOnAndOff_FromTheChannel()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        await host.AdminAsync();

        Run on = await RunAsync(host, ["key-passwords", "on", "--account", Admin], AdminPassword);
        Run whileOn = await RunAsync(host, ["key-passwords", "status", "--json", "--account", Admin], AdminPassword);
        Run whileOnInWords = await RunAsync(host, ["key-passwords", "status", "--account", Admin], AdminPassword);
        Run off = await RunAsync(host, ["key-passwords", "off", "--account", Admin], AdminPassword);
        Run whileOff = await RunAsync(host, ["key-passwords", "status", "--account", Admin], AdminPassword);

        Assert.Equal((ExitCode.Done, 1), (on.Exit, on.Asked));
        using JsonDocument status = JsonDocument.Parse(whileOn.Out);
        Assert.True(status.RootElement.GetProperty("on").GetBoolean());
        Assert.True(status.RootElement.GetProperty("changeableHere").GetBoolean());
        Assert.Equal(
            $"The data key is kept under the administrators' passwords: after a restart, nothing runs until one of them unlocks it.{Environment.NewLine}It can be changed from here.{Environment.NewLine}",
            whileOnInWords.Out);
        Assert.Equal(ExitCode.Done, off.Exit);
        Assert.StartsWith("The data key is under the system's protection", whileOff.Out, StringComparison.Ordinal);
    }

    // A key made without --file is shown once, in the command's output, and
    // that key signs in: the answer holds the key itself, on its own line
    // after the key's id. Risk: a key made and never shown could not be used
    // by anybody, and could only be revoked.
    [Fact]
    public async Task AKeyMadeWithoutAFile_IsShown_AndSignsIn()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        string file = await ServiceAsync(host);

        Run made = await RunAsync(host, ["keys", "add", "Scada", "--account", Admin], AdminPassword);
        string id = Assert.Single(host.Users.Find("Scada")!.Keys!).Id;
        string[] lines = made.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        PrivateFile.Replace(file, stream => stream.Write(Encoding.UTF8.GetBytes(lines[^1])));
        Run used = await RunAsync(host, ["state", "--key-file", file]);

        Assert.Equal(ExitCode.Done, made.Exit);
        Assert.Contains(id, lines[0], StringComparison.Ordinal);
        Assert.Equal(2, lines.Length);
        Assert.Equal((ExitCode.Done, 0), (used.Exit, used.Asked));
    }

    // The accounts list says of a service account that it is one, and lists
    // each of its keys with its id, its label and the day it was made; it
    // says of each administrator, while the data key is under passwords,
    // whether the password already unlocks it or will from the next sign-in,
    // and says nothing of the kind of anybody else. Risk: a person managing
    // keys could not tell a service from a person, nor which key to revoke,
    // and could lock an administrator out of the data key without knowing.
    // Tried with one service with a labelled key, an administrator who has a
    // slot, another who has not yet, and an operator.
    [Fact]
    public async Task TheAccountsList_ShowsServices_TheirKeys_AndWhoUnlocksTheDataKey()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        string file = await ServiceAsync(host);
        await RunAsync(host, ["keys", "add", "Scada", "--label", "line 3", "--file", file, "--account", Admin], AdminPassword);
        await host.SignedInAsync("Carla", Password, Role.Operator);
        await RunAsync(host, ["key-passwords", "on", "--account", Admin], AdminPassword);
        await RunAsync(host, ["accounts", "add", "Boss", "--role", "Administrator", "--account", Admin], AdminPassword, Password, Password);
        string id = Assert.Single(host.Users.Find("Scada")!.Keys!).Id;

        Run listed = await RunAsync(host, ["accounts", "list", "--account", Admin], AdminPassword);

        string[] lines = listed.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        string Of(string start) => Assert.Single(lines, line => line.StartsWith(start, StringComparison.Ordinal));
        Assert.EndsWith("  unlocks the data key", Of(Admin + "  "), StringComparison.Ordinal);
        Assert.EndsWith("  unlocks the data key from the next sign-in", Of("Boss  "), StringComparison.Ordinal);
        Assert.Equal("Carla  Operator", Of("Carla  "));
        Assert.EndsWith("  service", Of("Scada  "), StringComparison.Ordinal);
        string key = Of("  key ");
        Assert.StartsWith($"  key {id}  line 3  made ", key, StringComparison.Ordinal);
        Assert.Matches(@"made \d{4}-\d{2}-\d{2} \d{2}:\d{2}$", key);
    }

    // A service account, Scada, and where its key file goes.
    private static async Task<string> ServiceAsync(StudioHost host)
    {
        await host.AdminAsync();
        await RunAsync(host, ["accounts", "add-service", "Scada", "--account", Admin], AdminPassword);
        return Path.Combine(host.Data, "scada.key");
    }
}
