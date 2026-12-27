using System.CommandLine;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.Commands;

// DataRelay key-copy: the data key alone, under a password, written into a
// new private file; and put back from such a file in place of a key that
// will not open, or one locked under passwords nobody remembers, through the
// route the page served meanwhile uses. Over the local channel the routes ask
// for no code from the data folder: whoever reaches the channel can read it.
public static class KeyCopyCommand
{
    private const string Path = "/api/key-copy";
    private const string ExportPath = "/api/key-copy/export";
    private const string LostRestorePath = "/api/lost-key/restore";
    private const string LockedRestorePath = "/api/unlock/restore";

    // The largest copy the routes take, their body being the file in base64.
    private static readonly long LargestFile = InputFile.LargestFor(KeyCopyEndpoints.MaxBodyBytes);

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("key-copy", "Make a key copy, the data key under a password, or put the key back from one.")
        {
            kit.Reads("status", "Say when the last key copy was made, and whether a new one is due.", Path, Status),
            Export(kit), Restore(kit)
        };
    }

    private static RouteCommand Export(CommandKit kit)
    {
        var file = new Argument<FileInfo>("file") { Description = "The new file to write the key copy into, readable by this account, the administrators and the system alone." };
        RouteCommand command = kit.SignsInByPassword(new RouteCommand(
            "export",
            "Write the data key into a new file under a password asked twice without echo: with a snapshot, what brings this installation back on another computer.",
            $"POST {ExportPath}") { file });
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient signedIn, Secret own) = await kit.SignedInByPasswordAsync(parsed, cancel);
            await using StudioClient client = signedIn;
            string target = parsed.GetValue(file)!.FullName;
            await NewPrivateFile.FillAsync(target, "The key copy file", () =>
            {
                Secret password = kit.Terminal.AskNewSecret("The key copy's password: ", "The key copy's password, again: ");
                return client.PostForFileAsync(ExportPath, new KeyCopyEndpoints.ExportRequest { Password = password.Reveal(), OwnPassword = own.Reveal() }, cancel);
            }, cancel);
            await kit.Terminal.Out.WriteLineAsync($"The key copy is in {target}.", cancel);
        });
        return command;
    }

    private static RouteCommand Restore(CommandKit kit)
    {
        var file = new Argument<FileInfo>("file") { Description = "A key copy made by DataRelay." };
        RouteCommand command = kit.Answers(new RouteCommand(
            "restore",
            "Put the data key back from a key copy, its password asked without echo, while the key will not open or waits for a password nobody remembers.",
            $"POST {LostRestorePath}",
            $"POST {LockedRestorePath}") { file });
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient connected, JsonElement access) = await kit.ConnectAsync(cancel);
            await using StudioClient client = connected;

            // Where the key stands decides which page's route, as it decides
            // which page DataRelay serves.
            (string path, string next) = WhereTo(access);
            byte[] copy = await InputFile.ReadAsync(parsed.GetValue(file)!.FullName, "The key copy", LargestFile, cancel);
            Secret password = kit.Terminal.AskPassword("The key copy's password: ");
            var body = new LostKeyEndpoints.RestoreRequest { File = Convert.ToBase64String(copy), Password = password.Reveal() };
            await kit.KeyReplacedAsync(parsed, await client.PostAsync(path, body, cancel), folder => (folder is null ? "The key is back" : $"The key is back; the one it replaced is in {folder}") + $". {next}");
        });
        return command;
    }

    // Said before a password is asked, so nobody types one in vain; the route
    // still decides.
    private static (string Path, string Next) WhereTo(JsonElement access)
    {
        if (access.TryGetProperty("locked", out JsonElement locked) && locked.ValueKind == JsonValueKind.Object)
        {
            return (LockedRestorePath, "DataRelay is starting.");
        }

        if (CommandKit.KeyIsLost(access))
        {
            return (LostRestorePath, "Start DataRelay again to go on.");
        }

        throw new CommandException(
            ExitCode.Declined,
            CommandKit.WhyNotNow(access) ?? "DataRelay's data key opens, so there is nothing to put back. A new installation takes a key copy with its snapshot: DataRelay setup restore.");
    }

    private static string Status(JsonElement status)
    {
        string last = CommandKit.TextOf(status, "lastCopy", "never made here");
        return $"Last key copy: {last}{(CommandKit.Yes(status, "copyDue") ? "; a new one is due, since none holds the key in use" : "")}.{Environment.NewLine}";
    }
}
