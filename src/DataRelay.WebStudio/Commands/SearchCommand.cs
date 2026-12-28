using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Search;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Search;

namespace DataRelay.WebStudio.Commands;

// DataRelay stations search: the search of devices the page opens a new
// station with, waited for to its end, read or stopped. What a probe asks,
// which may be a password, is asked without echo, never taken from the
// arguments, which other accounts on the computer can read.
public static class SearchCommand
{
    private const string Path = "/api/search";
    private const string StopPath = "/api/search/stop";

    private static readonly string[] DeviceParts = ["controller", "model", "orderNumber", "firmware", "name", "address", "mac", "state"];

    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var ranges = new Option<string[]>("--range") { Description = "Addresses to search beyond this computer's networks, as 10.0.7.1-10.0.7.254 or one alone; may be repeated." };
        var asks = new Option<string[]>("--ask") { Description = "What a probe asks for a search, as probe.field, asked without echo; may be repeated." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "search",
            "Search this computer's networks for devices to make a station for, and wait for what is found; Ctrl+C stops the search it began.",
            $"POST {Path}")
        {
            ranges, asks,
            kit.Reads("show", "Show the search that is running, or the last one's results.", Path, Text),
            Stop(kit)
        }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            SearchEndpoints.AskedRange[] asked = [.. (parsed.GetValue(ranges) ?? []).Select(Range)];
            (string Probe, string Field)[] fields = [.. (parsed.GetValue(asks) ?? []).Select(Field)];
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            Dictionary<string, Dictionary<string, string?>?> typed = [];
            foreach ((string probe, string field) in fields)
            {
                Secret value = kit.Terminal.AskSecret($"{probe}.{field}: ") ?? throw new CommandException(ExitCode.Refused, "Nothing was given, so nothing was searched.");
                if (!typed.TryGetValue(probe, out Dictionary<string, string?>? values) || values is null)
                {
                    typed[probe] = values = [];
                }

                values[field] = value.Reveal();
            }

            await SearchAsync(kit, parsed, client, new SearchEndpoints.SearchAsked(asked, typed), cancel);
        });
        return command;
    }

    private static async Task SearchAsync(CommandKit kit, ParseResult parsed, StudioClient client, SearchEndpoints.SearchAsked body, CancellationToken cancel)
    {
        // Not cut short: without its answer nobody knows whose search it is,
        // and Ctrl+C could not stop the one this began.
        string answer = await client.PostAsync(Path, body, CancellationToken.None);
        bool began;
        using (JsonDocument json = JsonDocument.Parse(answer))
        {
            began = json.RootElement.GetProperty("began").GetBoolean();
        }

        if (!began)
        {
            await kit.Terminal.Error.WriteLineAsync("A search was already running: this is that one, which goes where it was asked to.", cancel);
        }

        try
        {
            do
            {
                await Task.Delay(ReadEvery, cancel);
                answer = await client.GetAsync(Path, cancel);
            }
            while (StateOf(answer) == nameof(SearchState.Running));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested && began)
        {
            // Briefly: after Ctrl+C the process is given two seconds to end.
            using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                await client.PostAsync(StopPath, null, brief.Token);
            }
            catch (Exception exception) when (exception is CommandException or OperationCanceledException)
            {
                // Ctrl+C has already cancelled the command's token: the
                // message is written on none, or it would never be.
                await kit.Terminal.Error.WriteLineAsync("The search could not be stopped: DataRelay stations search stop does it.", CancellationToken.None);
            }

            throw;
        }

        await kit.WriteAsync(parsed, answer, Text);
        if (StateOf(answer) is var state and not nameof(SearchState.Finished))
        {
            throw new CommandException(ExitCode.Fault, $"The search did not go through everything: {state ?? "its results are no longer kept"}.");
        }
    }

    private static RouteCommand Stop(CommandKit kit)
    {
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("stop", "Stop the search, for everybody; what it found is kept some minutes.", $"POST {StopPath}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await kit.WriteAsync(parsed, await client.PostAsync(StopPath, null, cancel), Text);
        });
        return command;
    }

    private static SearchEndpoints.AskedRange Range(string text)
    {
        string[] ends = text.Split('-', StringSplitOptions.TrimEntries);
        return ends.Length <= 2
            ? new SearchEndpoints.AskedRange(ends[0], ends[^1])
            : throw new CommandException(ExitCode.Refused, $"'{text}' is no range: write its first and last address, as 10.0.7.1-10.0.7.254.");
    }

    private static (string Probe, string Field) Field(string text) =>
        text.Split('.') is [{ Length: > 0 } probe, { Length: > 0 } field]
            ? (probe, field)
            : throw new CommandException(ExitCode.Refused, $"'{text}' names no probe's field: write it as probe.field.");

    private static string? StateOf(string answer)
    {
        using JsonDocument json = JsonDocument.Parse(answer);
        JsonElement search = json.RootElement.GetProperty("search");
        return search.ValueKind == JsonValueKind.Object ? search.GetProperty("state").GetString() : null;
    }

    private static string Text(JsonElement answer)
    {
        JsonElement search = answer.GetProperty("search");
        if (search.ValueKind != JsonValueKind.Object)
        {
            return $"There is no search.{Environment.NewLine}";
        }

        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{search.GetProperty("state").GetString()}");
        foreach (JsonElement source in search.GetProperty("sources").EnumerateArray())
        {
            text.AppendLine(Source(source));
        }

        foreach (JsonElement device in search.GetProperty("devices").EnumerateArray())
        {
            text.AppendLine(Device(device));
        }

        if (CommandKit.Yes(search, "leftOut"))
        {
            text.AppendLine("More devices answered than a search keeps, so one may be missing: search a smaller range.");
        }

        return text.ToString();
    }

    private static string Source(JsonElement source)
    {
        string kind = source.GetProperty("kind").GetString()!;
        string[] names = [kind, CommandKit.TextOf(source, "name", ""), CommandKit.TextOf(source, "interface", "")];
        string where = string.Join("  ", names.Where(name => name.Length > 0));
        return source.GetProperty("obstacle") is { ValueKind: JsonValueKind.Object } obstacle
            ? $"  {where}  {obstacle.GetProperty("message").GetString()}"
            : string.Create(CultureInfo.InvariantCulture, $"  {where}  {source.GetProperty("done").GetInt32()} of {source.GetProperty("total").GetInt32()}, {source.GetProperty("found").GetInt32()} found");
    }

    // A device's every part in one order, so a column is always the same
    // thing; what it did not say is a dash.
    private static string Device(JsonElement device)
    {
        var text = new StringBuilder(string.Join("  ", DeviceParts.Select(part => CommandKit.TextOf(device, part))));
        string[] others = [.. device.GetProperty("otherAddresses").EnumerateArray().Select(address => address.GetString()!)];
        if (others.Length > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"  also at {string.Join(", ", others)}");
        }

        foreach (JsonElement answer in device.GetProperty("answers").EnumerateArray())
        {
            text.Append(CultureInfo.InvariantCulture, $"  {answer.GetProperty("protocol").GetString()} {answer.GetProperty("address").GetString()}:{answer.GetProperty("port").GetInt32()}");
        }

        if (CommandKit.TextOf(device, "station", "") is { Length: > 0 } station)
        {
            text.Append(CultureInfo.InvariantCulture, $"  station {station}");
        }

        if (CommandKit.TextOf(device, "neighbourOf", "") is { Length: > 0 } neighbour)
        {
            text.Append(CultureInfo.InvariantCulture, $"  neighbour of {neighbour} at {CommandKit.TextOf(device, "neighbourPort")}");
        }

        return text.ToString();
    }
}
