using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// DataRelay keys: a service account's API keys, made and shown once, or
// revoked; DataRelay accounts list lists them.
public static class KeysCommand
{
    private const string AddRoute = "/api/users/{name}/keys";
    private const string OneRoute = "/api/users/{name}/keys/{id}";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("keys", "Make an API key for a service account, or revoke one.")
        {
            Add(kit), Revoke(kit)
        };
    }

    private static RouteCommand Add(CommandKit kit)
    {
        var account = new Argument<string>("account") { Description = "The service account's name." };
        var label = new Option<string>("--label") { Description = "What the key is for, as the list shows it." };
        var file = new Option<FileInfo>("--file")
        {
            Description = "Write the key into this new file instead of showing it, ready for --key-file: readable by this account, the administrators and the system alone."
        };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "add",
            "Make a key for a service account. DataRelay keeps only its hash: the key is shown once, or written once with --file.",
            $"POST {AddRoute}") { account, label, file }));
        command.Validators.Add(result =>
        {
            if (result.GetResult(file) is not null && result.GetResult(kit.Json) is not null)
            {
                result.AddError("Give --file or --json, not both: the JSON holds the key.");
            }
        });
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string name = parsed.GetValue(account)!;
            string path = StudioClient.PathOf(AddRoute, name);
            var body = new UserEndpoints.KeyRequest(parsed.GetValue(label));
            if (parsed.GetValue(file) is not { } target)
            {
                await kit.WriteAsync(parsed, await client.PostAsync(path, body, cancel), Shown);
                return;
            }

            await kit.Terminal.Out.WriteAsync(await KeptAsync(client, path, body, name, target.FullName, cancel), cancel);
        });
        return command;
    }

    // The file is made before the key, so a key is never made that cannot
    // be kept, and it goes again on any failure, so no part of a key is left
    // in it; a key made but not kept is named, to be revoked.
    private static async Task<string> KeptAsync(StudioClient client, string path, UserEndpoints.KeyRequest body, string account, string file, CancellationToken cancel)
    {
        (FileStream stream, string plain) = NewPrivateFile.Create(file, "The key file");
        string? answer = null;
        string? id = null;
        try
        {
            answer = await client.PostAsync(path, body, cancel);
            using JsonDocument made = JsonDocument.Parse(answer);
            id = made.RootElement.GetProperty("id").GetString();
            await using (var writer = new StreamWriter(stream))
            {
                await writer.WriteLineAsync(made.RootElement.GetProperty("key").GetString() ?? throw new JsonException("The answer holds no key."));
                await writer.FlushAsync(cancel);
                stream.Flush(flushToDisk: true);
            }

            return $"Key {id} is in {file}.{Environment.NewLine}";
        }
        catch (Exception exception)
        {
            // A stream whose writer failed to flush may fail again here; the
            // file goes all the same.
            try
            {
                await stream.DisposeAsync();
            }
            catch (Exception closing) when (closing is IOException or UnauthorizedAccessException)
            {
            }

            string left = NewPrivateFile.Removed(plain) ? "" : $" Delete {file}, which may hold part of it.";
            if (answer is null)
            {
                if (NewPrivateFile.Naming(exception, left) is { } named)
                {
                    throw named;
                }

                throw;
            }

            throw new CommandException(
                exception is OperationCanceledException ? ExitCode.Interrupted : ExitCode.Fault,
                $"A key of {account} was made but not kept in {file} ({exception.Message}): revoke it with {(id is null ? $"DataRelay keys revoke: it is the newest key of {account} in DataRelay accounts list" : $"DataRelay keys revoke {account} {id}")}.{left}");
        }
    }

    private static RouteCommand Revoke(CommandKit kit)
    {
        var account = new Argument<string>("account") { Description = "The service account's name." };
        var id = new Argument<string>("id") { Description = "The key's id, as DataRelay accounts list shows it." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "revoke",
            "Revoke a service account's key: a system still using it is refused from then on.",
            $"DELETE {OneRoute}") { account, id }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await client.DeleteAsync(StudioClient.PathOf(OneRoute, parsed.GetValue(account)!, parsed.GetValue(id)!), cancel);
            await kit.SayAsync(parsed, $"The key {parsed.GetValue(id)} of {parsed.GetValue(account)} is revoked.");
        });
        return command;
    }

    private static string Shown(JsonElement answer)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Key {answer.GetProperty("id").GetString()}, shown this once; DataRelay keeps only its hash:");
        text.AppendLine(answer.GetProperty("key").GetString());
        return text.ToString();
    }
}
