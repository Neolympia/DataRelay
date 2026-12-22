using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Snapshot;

namespace DataRelay.WebStudio.Commands;

// DataRelay snapshot: the data folder as one file, made into a new private
// file, or a file put aside for the next start, or that one discarded, as on
// the Backup page.
public static class SnapshotCommand
{
    private const string Path = "/api/snapshot";
    private const string ExportPath = "/api/snapshot/export";
    private const string ImportPath = "/api/snapshot/import";
    private const string CancelPath = "/api/snapshot/cancel";

    // The largest file the import route takes, its body being the file in
    // base64.
    private static readonly long LargestFile = InputFile.LargestFor(SnapshotEndpoints.MaxBodyBytes);

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("snapshot", "Make a snapshot of the data folder, put one aside for the next start, or discard it.")
        {
            kit.Reads("status", "Say when the last snapshot was made, and what waits for the next start.", Path, Status),
            Export(kit), Import(kit), Cancel(kit)
        };
    }

    private static RouteCommand Export(CommandKit kit)
    {
        var file = new Argument<FileInfo>("file") { Description = "The new file to write the snapshot into, readable by this account, the administrators and the system alone." };
        var noPassword = new Option<bool>("--no-password") { Description = "Seal the file with the data key alone, with no password of yours: it then opens only beside that key." };
        RouteCommand command = kit.SignsIn(new RouteCommand(
            "export",
            "Write the stations, credentials, accounts, where the audit log is copied to and DataRelay's own certificates into a new file, under a password asked twice without echo.",
            $"POST {ExportPath}") { file, noPassword });
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string target = parsed.GetValue(file)!.FullName;
            await NewPrivateFile.FillAsync(target, "The snapshot file", () =>
            {
                Secret? password = parsed.GetValue(noPassword)
                    ? null
                    : kit.Terminal.AskNewSecret("The snapshot's password: ", "The snapshot's password, again: ");
                return client.PostForFileAsync(ExportPath, new SnapshotEndpoints.ExportRequest { Password = password?.Reveal() }, cancel);
            }, cancel);
            await kit.Terminal.Out.WriteLineAsync($"The snapshot is in {target}.", cancel);
        });
        return command;
    }

    private static RouteCommand Import(CommandKit kit)
    {
        var file = new Argument<FileInfo>("file") { Description = "A snapshot file made by DataRelay." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "import",
            "Put a snapshot aside for the next start, which replaces the data folder with it; nothing changes until then. Its password, if it has one, is asked without echo.",
            $"POST {ImportPath}") { file }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            byte[] content = await InputFile.ReadAsync(parsed.GetValue(file)!.FullName, "The snapshot", LargestFile, cancel);
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string encoded = Convert.ToBase64String(content);
            string answer = await UnderPasswordAsync(kit, password => client.PostAsync(ImportPath, new SnapshotEndpoints.ImportRequest { File = encoded, Password = password }, cancel));

            await kit.WriteAsync(parsed, answer, summary => $"Put aside for the next start, which replaces the data folder with it: {Summary(summary)}.{Environment.NewLine}");
        });
        return command;
    }

    // A snapshot sent as the page sends it: its password asked, without
    // echo, only when the route says the file has one.
    public static async Task<string> UnderPasswordAsync(CommandKit kit, Func<string?, Task<string>> send)
    {
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            return await send(null);
        }
        catch (CommandException refused) when (refused.Code == "snapshot.passwordNeeded")
        {
            Secret password = kit.Terminal.AskPassword("The snapshot's password: ");
            return await send(password.Reveal());
        }
    }

    private static RouteCommand Cancel(CommandKit kit)
    {
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "cancel",
            "Discard the snapshot put aside for the next start.",
            $"POST {CancelPath}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await client.PostAsync(CancelPath, null, cancel);
            await kit.SayAsync(parsed, "The snapshot put aside is discarded; the next start leaves the data folder as it is.");
        });
        return command;
    }

    private static string Status(JsonElement status)
    {
        var text = new StringBuilder();
        string last = CommandKit.TextOf(status, "lastSnapshot", "never made here");
        text.AppendLine(CultureInfo.InvariantCulture, $"Last snapshot: {last}{(CommandKit.Yes(status, "snapshotDue") ? "; a new one is due" : "")}.");
        if (CommandKit.Yes(status, "keyCopyDue"))
        {
            text.AppendLine("A key copy is due: a snapshot opens only beside the key it was made under (DataRelay key-copy export).");
        }

        if (!CommandKit.Yes(status, "keyWorks"))
        {
            text.AppendLine("The data key will not open, or nothing here can keep one: no snapshot can be made or read.");
        }

        if (status.TryGetProperty("pending", out JsonElement pending) && pending.ValueKind == JsonValueKind.Object)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Waiting for the next start: {Summary(pending)}.");
        }
        else if (CommandKit.Yes(status, "pendingUnreadable"))
        {
            text.AppendLine("A snapshot waits for the next start but will not open, so the start would leave the data folder as it is: import it again, or cancel it.");
        }

        return text.ToString();
    }

    // What a snapshot holds, as its summary says it.
    public static string Summary(JsonElement summary) => string.Create(
        CultureInfo.InvariantCulture,
        $"made {CommandKit.TextOf(summary, "madeAt")} on {CommandKit.TextOf(summary, "computer")}, {summary.GetProperty("stations").GetArrayLength()} station(s), {summary.GetProperty("credentials").GetArrayLength()} credential(s), {summary.GetProperty("accounts").GetInt32()} account(s)");
}
