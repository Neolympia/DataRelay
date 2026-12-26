using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;

namespace DataRelay.WebStudio.Commands;

// DataRelay accounts: the accounts as the Users page lists them, and each
// change it makes to one, for whoever may manage them; and an owner's way back
// in, which the page does not have.
public static class AccountsCommand
{
    private const string Path = "/api/users";
    private const string ServicesRoute = "/api/users/services";
    private const string AccessRoute = "/api/users/{name}/access";
    private const string PasswordRoute = "/api/users/{name}/password";
    private const string OneRoute = "/api/users/{name}";
    private const string RecoverPath = "/api/access/recover";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("accounts", "List DataRelay's accounts, add one, change its role, grants or password, or remove it.")
        {
            kit.Reads("list", "List the accounts, their role and grants and a service's keys.", Path, answer => string.Concat(answer.EnumerateArray().Select(Line))),
            AddPerson(kit), AddService(kit), SetAccess(kit), SetPassword(kit), Recover(kit), Remove(kit)
        };
    }

    // An account as the list shows it, on one line, its keys below it.
    private static string Line(JsonElement account)
    {
        var text = new StringBuilder();
        string access = string.Join(", ", [account.GetProperty("role").GetString(), .. account.GetProperty("grants").EnumerateArray().Select(grant => grant.GetString())]);
        text.Append(CultureInfo.InvariantCulture, $"{account.GetProperty("name").GetString()}  {access}");
        if (account.GetProperty("service").GetBoolean())
        {
            text.Append("  service");
        }

        if (account.TryGetProperty("keySlot", out JsonElement slot) && slot.ValueKind != JsonValueKind.Null)
        {
            text.Append(slot.GetBoolean() ? "  unlocks the data key" : "  unlocks the data key from the next sign-in");
        }

        text.AppendLine();
        if (account.TryGetProperty("keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement key in keys.EnumerateArray())
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  key {key.GetProperty("id").GetString()}  {key.GetProperty("label").GetString()}  made {Made(key)}");
            }
        }

        return text.ToString();
    }

    private static RouteCommand AddPerson(CommandKit kit)
    {
        var name = NameArgument("The new account's name.");
        var role = RoleOption();
        var grants = GrantsOption();
        RouteCommand command = kit.Answers(kit.SignsInByPassword(new RouteCommand("add", "Add a person's account; its password is asked twice, without echo.", $"POST {Path}") { name, role, grants }));
        RunsWithNewPassword(kit, command, name, kit.SignedInAsync, async (client, parsed, account, password, cancel) =>
        {
            var body = new UserEndpoints.NewAccount(account, password.Reveal(), parsed.GetValue(role), parsed.GetValue(grants));
            await kit.WriteAsync(parsed, await client.PostAsync(Path, body, cancel), Line);
        });
        return command;
    }

    private static RouteCommand AddService(CommandKit kit)
    {
        var name = NameArgument("The new service account's name.");
        var role = RoleOption();
        var grants = GrantsOption();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("add-service", "Add a service account, for a system that signs in with a key (DataRelay keys add); Observer unless a role is given.", $"POST {ServicesRoute}") { name, role, grants }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            var body = new UserEndpoints.NewService(parsed.GetValue(name), parsed.GetValue(role), parsed.GetValue(grants));
            await kit.WriteAsync(parsed, await client.PostAsync(ServicesRoute, body, cancel), Line);
        });
        return command;
    }

    private static RouteCommand SetAccess(CommandKit kit)
    {
        var name = NameArgument("The account's name.");
        var role = RoleOption();
        var grants = GrantsOption();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("access", "Give an account the role and grants named, in place of the ones it has.", $"PUT {AccessRoute}") { name, role, grants }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            var body = new UserEndpoints.AccessChoice(parsed.GetValue(role), parsed.GetValue(grants));
            await kit.WriteAsync(parsed, await client.PutAsync(StudioClient.PathOf(AccessRoute, parsed.GetValue(name)!), body, cancel), Line);
        });
        return command;
    }

    private static RouteCommand SetPassword(CommandKit kit)
    {
        var name = NameArgument("The account's name.");
        RouteCommand command = kit.Answers(kit.SignsInByPassword(new RouteCommand("password", "Set another person's password, asked twice without echo; one's own is changed with DataRelay password.", $"POST {PasswordRoute}") { name }));
        RunsWithNewPassword(kit, command, name, kit.SignedInAsync, async (client, parsed, account, password, cancel) =>
        {
            await client.PostAsync(StudioClient.PathOf(PasswordRoute, account), new UserEndpoints.PasswordChoice(password.Reveal()), cancel);
            await kit.SayAsync(parsed, PasswordSet(account));
        });
        return command;
    }

    // Takes no account to sign in with: whoever needs it has none that opens.
    private static RouteCommand Recover(CommandKit kit)
    {
        var name = NameArgument("The owner's name.");
        RouteCommand command = kit.Answers(new RouteCommand(
            "recover",
            "Set the password of an owner nobody can sign in as, asked twice without echo; no account signs in, and the audit log records which system account did it.",
            $"POST {RecoverPath}") { name });
        RunsWithNewPassword(kit, command, name, (_, cancel) => kit.WithAccountsAsync(cancel), async (client, parsed, account, password, cancel) =>
        {
            await client.PostAsync(RecoverPath, new AccessEndpoints.Recovery { Name = account, Password = password.Reveal() }, cancel);
            await kit.SayAsync(parsed, PasswordSet(account));
        });
        return command;
    }

    private static string PasswordSet(string account) => $"The password of {account} is set; its sessions are closed.";

    private static RouteCommand Remove(CommandKit kit)
    {
        var name = NameArgument("The account's name.");
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("remove", "Remove an account; its sessions and keys end with it.", $"DELETE {OneRoute}") { name }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string account = parsed.GetValue(name)!;
            await client.DeleteAsync(StudioClient.PathOf(OneRoute, account), cancel);
            await kit.SayAsync(parsed, $"{account} is removed.");
        });
        return command;
    }

    // Connected as the command connects, then the named account's new password
    // asked twice.
    private static void RunsWithNewPassword(CommandKit kit, RouteCommand command, Argument<string> name, Func<ParseResult, CancellationToken, Task<StudioClient>> connect, Func<StudioClient, ParseResult, string, Secret, CancellationToken, Task> work) =>
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await connect(parsed, cancel);
            string account = parsed.GetValue(name)!;
            Secret password = kit.Terminal.AskNewSecret($"Password of {account}: ", $"Password of {account}, again: ");
            await work(client, parsed, account, password, cancel);
        });

    private static Argument<string> NameArgument(string description) => new("name") { Description = description };

    // Not required here: whether an account may go without a role is the
    // route's to say (a service account is given Observer).
    private static Option<Role?> RoleOption() => new("--role")
    {
        Description = "The account's role."
    };

    private static Option<Grant[]> GrantsOption() => new("--grant")
    {
        Description = "A power given on top of the role; repeat it for each."
    };

    // In this computer's time, as a person at its terminal reads a date.
    private static string Made(JsonElement key) =>
        key.GetProperty("created").GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
