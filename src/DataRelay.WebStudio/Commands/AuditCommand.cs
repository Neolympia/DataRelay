using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// DataRelay audit: the audit log as the auditor reads it on the page, newest
// first and filtered as there, and its verification.
public static class AuditCommand
{
    private const string Path = "/api/audit";
    private const string VerifyPath = "/api/audit/verify";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("audit", "Read the audit log, newest first, or verify that it is intact.")
        {
            List(kit), Verify(kit)
        };
    }

    private static RouteCommand List(CommandKit kit)
    {
        var from = new Option<DateTimeOffset?>("--from") { Description = "Only entries from this moment on, as 2026-11-01 or 2026-11-01T08:00+01:00." };
        var to = new Option<DateTimeOffset?>("--to") { Description = "Only entries before this moment." };
        var actor = new Option<string>("--actor") { Description = "Only entries by this name, as whoever acted gave it, ignoring case." };
        var action = new Option<AuditAction?>("--action") { HelpName = "action", Description = "Only entries of this kind, as StationSaved or SignedIn; a kind DataRelay does not know is refused with the list of all." };
        var target = new Option<string>("--target") { Description = "Only entries about this station, account or certificate, ignoring case." };
        var before = new Option<string?>("--before") { Description = "Only entries older than where a page already read stopped: the place it named." };
        var limit = new Option<int?>("--limit") { Description = "How many entries at most; DataRelay sets the default and the largest." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "list",
            "List the audit log's entries, newest first, each marked when its text is no longer the one written.",
            $"GET {Path}") { from, to, actor, action, target, before, limit }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string query = Query(
                ("from", parsed.GetValue(from)?.ToString("o", CultureInfo.InvariantCulture)),
                ("to", parsed.GetValue(to)?.ToString("o", CultureInfo.InvariantCulture)),
                ("actor", parsed.GetValue(actor)),
                ("action", parsed.GetValue(action)?.ToString()),
                ("target", parsed.GetValue(target)),
                ("before", parsed.GetValue(before)),
                ("limit", parsed.GetValue(limit)?.ToString(CultureInfo.InvariantCulture)));
            string answer = await client.GetAsync(Path + query, cancel);
            await kit.WriteAsync(parsed, answer, Page);

            // Where the next page starts, beside the entries rather than
            // among them, so what is written out stays the entries alone.
            using JsonDocument page = JsonDocument.Parse(answer);
            if (!parsed.GetValue(kit.Json) && page.RootElement.GetProperty("next") is { ValueKind: JsonValueKind.String } next)
            {
                await kit.Terminal.Error.WriteLineAsync($"More entries are older: add --before {next.GetString()}.", cancel);
            }
        });
        return command;
    }

    private static string Query(params (string Name, string? Value)[] parameters)
    {
        string[] given = [.. parameters.Where(parameter => parameter.Value is not null)
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(parameter.Value!)}")];
        return given.Length == 0 ? string.Empty : "?" + string.Join('&', given);
    }

    private static string Page(JsonElement answer)
    {
        JsonElement[] entries = [.. answer.GetProperty("entries").EnumerateArray()];
        return entries.Length == 0
            ? $"No entry.{Environment.NewLine}"
            : string.Concat(entries.Select(Entry));
    }

    private static string Entry(JsonElement found)
    {
        JsonElement entry = found.GetProperty("entry");
        JsonElement actor = entry.GetProperty("actor");
        string time = entry.GetProperty("time").GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        string address = CommandKit.TextOf(actor, "address", string.Empty);
        string by = $"{CommandKit.TextOf(actor, "name")} ({actor.GetProperty("via").GetString()}{(address.Length > 0 ? ", " + address : string.Empty)})";
        string target = CommandKit.TextOf(entry, "target", string.Empty);

        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"#{entry.GetProperty("sequence").GetInt64()}  {time}  {entry.GetProperty("action").GetString()}  {by}{(target.Length > 0 ? "  " + target : string.Empty)}");
        if (!found.GetProperty("intact").GetBoolean())
        {
            text.AppendLine("  NOT INTACT: its text is no longer the one its hash was taken over");
        }

        if (CommandKit.TextOf(entry, "reason", string.Empty) is { Length: > 0 } reason)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  reason: {reason}");
        }

        if (entry.TryGetProperty("changes", out JsonElement changes) && changes.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement change in changes.EnumerateArray())
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {change.GetProperty("field").GetString()}: {CommandKit.TextOf(change, "before")} -> {CommandKit.TextOf(change, "after")}");
            }
        }

        if (CommandKit.TextOf(entry, "detail", string.Empty) is { Length: > 0 } detail)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {detail}");
        }

        if (entry.TryGetProperty("refers", out JsonElement refers) && refers.ValueKind == JsonValueKind.Number)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  answers #{refers.GetInt64()}");
        }

        return text.ToString();
    }

    // A log found damaged ends the command with its own exit code, so a
    // check run on a schedule needs no reading of the text to notice.
    private static RouteCommand Verify(CommandKit kit)
    {
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "verify",
            "Walk the whole audit log and say whether every entry is intact and follows the one before; exits with 8 when it is not.",
            $"GET {VerifyPath}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string answer = await client.GetAsync(VerifyPath, cancel);
            await kit.WriteAsync(parsed, answer, Verification);
            using JsonDocument verification = JsonDocument.Parse(answer);
            if (verification.RootElement.GetProperty("problems").GetArrayLength() > 0)
            {
                throw new CommandException(ExitCode.NotIntact, "The audit log is not intact.");
            }
        });
        return command;
    }

    private static string Verification(JsonElement answer)
    {
        var text = new StringBuilder();
        long entries = answer.GetProperty("entries").GetInt64();
        if (answer.GetProperty("first") is { ValueKind: JsonValueKind.Number } first && answer.GetProperty("last") is { ValueKind: JsonValueKind.Number } last)
        {
            string origin = answer.GetProperty("fromOrigin").GetBoolean()
                ? "from the first ever written"
                : "the older ones are no longer here";
            text.AppendLine(CultureInfo.InvariantCulture, $"{entries} entries, #{first.GetInt64()} to #{last.GetInt64()}: {origin}.");
        }
        else
        {
            text.AppendLine("The audit log holds no entry.");
        }

        foreach (JsonElement problem in answer.GetProperty("problems").EnumerateArray())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{problem.GetProperty("file").GetString()}:{problem.GetProperty("line").GetInt32()}  {Problem(problem.GetProperty("kind").GetString())}");
        }

        if (answer.GetProperty("problems").GetArrayLength() == 0)
        {
            text.AppendLine("Every entry is intact and follows the one before.");
        }

        return text.ToString();
    }

    private static string Problem(string? kind) => kind switch
    {
        nameof(AuditProblemKind.Unreadable) => "not an entry: torn, edited, or sealed for another month or key",
        nameof(AuditProblemKind.Altered) => "altered: its text no longer matches its hash",
        nameof(AuditProblemKind.OutOfChain) => "out of the chain: entries before it were removed, or it was inserted",
        nameof(AuditProblemKind.EndMissing) => "the newest entries, from here on, were removed",
        _ => kind ?? "unknown"
    };
}
