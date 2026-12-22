using System.CommandLine;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.FirstStart;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;

namespace DataRelay.WebStudio.Commands;

// DataRelay setup: the first account, made from this computer, where the
// one-time code of the log is not needed (the route decides it).
public static class SetupCommand
{
    private const string Path = "/api/access/setup";
    private const string RestorePath = "/api/first-start/restore";

    // The largest files the restore takes, its body being both in base64.
    private static readonly long LargestSnapshot = InputFile.LargestFor(SnapshotEndpoints.MaxBodyBytes);
    private static readonly long LargestKeyCopy = InputFile.LargestFor(KeyCopyEndpoints.MaxBodyBytes);

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var name = new Option<string>("--account") { Description = "The name of the first account; asked when not given. Its password is always asked twice, without echo." };
        var keyPasswords = new Option<bool>("--key-passwords") { Description = "Keep the data key under this account's password: after every restart nothing runs until an administrator unlocks it." };
        RouteCommand command = kit.Answers(new RouteCommand(
            "setup",
            "Make the first account, an owner, while DataRelay has none.",
            $"POST {Path}"));
        command.Options.Add(name);
        command.Options.Add(keyPasswords);
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient connected, JsonElement access) = await kit.ConnectAsync(cancel);
            await using StudioClient client = connected;

            // Said before a password is asked, so nobody types one in vain; the
            // route still decides.
            if (WhyNoSetup(access) is { } why)
            {
                throw new CommandException(ExitCode.Declined, why);
            }

            string account = kit.AskName(parsed.GetValue(name), "Name of the first account: ");
            Secret password = kit.Terminal.AskNewSecret($"Password of {account}: ", $"Password of {account}, again: ");
            var first = new AccessEndpoints.FirstAccount { Name = account, Password = password.Reveal(), KeyPasswords = parsed.GetValue(keyPasswords) };
            string answer = await client.PostAsync(Path, first, cancel);
            client.SessionOpened();
            await kit.WriteAsync(parsed, answer, json => Text(account, json));
        });
        command.Subcommands.Add(Restore(kit));
        return command;
    }

    // The first start's other way out: an installation brought back whole
    // from its snapshot and the key copy it opens under. Both files are read
    // and the copy's password asked before anything is sent; the snapshot's
    // only if it has one. Once it is in place DataRelay stops with exit code
    // 3 for the start that puts it to use.
    private static RouteCommand Restore(CommandKit kit)
    {
        var snapshot = new Argument<FileInfo>("snapshot") { Description = "The snapshot of the installation to bring back." };
        var keyCopy = new Argument<FileInfo>("key-copy") { Description = "The key copy of that installation, which the snapshot opens under." };
        RouteCommand command = kit.Answers(new RouteCommand(
            "restore",
            "Instead of a first account, bring an installation back from its snapshot and its key copy, their passwords asked without echo.",
            $"POST {RestorePath}") { snapshot, keyCopy });
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient connected, JsonElement access) = await kit.ConnectAsync(cancel);
            await using StudioClient client = connected;
            if (WhyNoSetup(access) is { } why)
            {
                throw new CommandException(ExitCode.Declined, why);
            }

            string snapshotFile = Convert.ToBase64String(await InputFile.ReadAsync(parsed.GetValue(snapshot)!.FullName, "The snapshot", LargestSnapshot, cancel));
            string copyFile = Convert.ToBase64String(await InputFile.ReadAsync(parsed.GetValue(keyCopy)!.FullName, "The key copy", LargestKeyCopy, cancel));
            Secret copyPassword = kit.Terminal.AskPassword("The key copy's password: ");
            string answer = await SnapshotCommand.UnderPasswordAsync(kit, password => client.PostAsync(
                RestorePath,
                new FirstStartEndpoints.RestoreRequest { KeyCopy = copyFile, KeyCopyPassword = copyPassword.Reveal(), Snapshot = snapshotFile, SnapshotPassword = password },
                cancel));
            await kit.WriteAsync(parsed, answer, Restored);
        });
        return command;
    }

    private static string? WhyNoSetup(JsonElement access) =>
        CommandKit.WhyNotNow(access) ?? (access.TryGetProperty("setupRequired", out JsonElement required) && required.ValueKind == JsonValueKind.True
                ? null
                : "The first account already exists.");

    private static string Restored(JsonElement restored)
    {
        string setAside = restored.TryGetProperty("setAsideIn", out JsonElement folder) && folder.ValueKind == JsonValueKind.String
            ? $" What the first start had made is in {folder.GetString()}."
            : "";
        return $"The snapshot is in place: {SnapshotCommand.Summary(restored.GetProperty("snapshot"))}.{setAside} DataRelay stops with exit code 3 to start again with it: a service manager starts it again, otherwise start it by hand.{Environment.NewLine}";
    }

    private static string Text(string account, JsonElement answer) =>
        answer.TryGetProperty("keyPasswords", out JsonElement on) && on.ValueKind == JsonValueKind.True
            ? $"{account} is DataRelay's first account. The data key is now kept under its password: after a restart, nothing runs until an administrator unlocks it.{Environment.NewLine}"
            : $"{account} is DataRelay's first account.{Environment.NewLine}";
}
