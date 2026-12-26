using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DataRelay.WebStudio.Commands;

// DataRelay stations versions: what a station was applied with each time,
// read, compared and gone back to.
public static class VersionsCommand
{
    private const string ListRoute = "/api/stations/{id}/versions";
    private const string OneRoute = "/api/stations/{id}/versions/{number}";
    private const string CompareRoute = "/api/stations/{id}/versions/{number}/compare";
    private const string ApplyRoute = "/api/stations/{id}/versions/{number}/apply";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("versions", "List a station's versions, one for each time it was applied, show or compare one, or go back to it.")
        {
            List(kit), Show(kit), Compare(kit),
            StationsCommand.Change(kit, "apply", "Go back to a version: the station runs from it, in place of what runs, as a new version; its saved file stays as it is.", ApplyRoute, StationsCommand.IdArgument(), "is applied", NumberArgument())
        };
    }

    private static RouteCommand List(CommandKit kit)
    {
        var id = StationsCommand.IdArgument();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("list", "List a station's versions, the newest first: when each was applied, by whom and why.", $"GET {ListRoute}") { id }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string answer = await client.GetAsync(StudioClient.PathOf(ListRoute, parsed.GetValue(id)!), cancel);
            await kit.WriteAsync(parsed, answer, versions => string.Concat(versions.GetProperty("versions").EnumerateArray().Select(Line)));
        });
        return command;
    }

    private static string Line(JsonElement version)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{version.GetProperty("number").GetInt32()}  ");
        JsonElement origin = version.GetProperty("origin");
        if (origin.ValueKind == JsonValueKind.Null)
        {
            return text.AppendLine("its file will not open").ToString();
        }

        string at = origin.GetProperty("at").GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        text.Append(CultureInfo.InvariantCulture, $"{at}  {CommandKit.TextOf(origin, "by")}  {origin.GetProperty("reason").GetString()}");
        if (origin.GetProperty("from").ValueKind == JsonValueKind.Number)
        {
            text.Append(CultureInfo.InvariantCulture, $"  from version {origin.GetProperty("from").GetInt32()}");
        }

        if (origin.GetProperty("approvedBy").GetString() is { } approver)
        {
            text.Append(CultureInfo.InvariantCulture, $"  approved by {approver}");
        }

        return text.AppendLine(CommandKit.Yes(version, "online") ? "  online" : string.Empty).ToString();
    }

    // The text as it was applied, so it can be written to a file and imported
    // as the saved one.
    private static RouteCommand Show(CommandKit kit) => One(kit, "show", "Write the text a station had in one of its versions.", OneRoute, (parsed, answer) =>
        kit.WriteTextAsync(parsed, answer, version => version.GetProperty("text").GetString() + Environment.NewLine));

    private static RouteCommand Compare(CommandKit kit) => One(kit, "compare", "Show where a version differs from what runs and from the saved file.", CompareRoute, (parsed, answer) =>
        kit.WriteAsync(parsed, answer, sides =>
            Differences(sides, "online", "what runs", "The station does not run.") + Differences(sides, "offline", "the saved file", "The station has no saved file that opens.")));

    private static string Differences(JsonElement answer, string side, string name, string none)
    {
        JsonElement differences = answer.GetProperty(side);
        if (differences.ValueKind == JsonValueKind.Null)
        {
            return none + Environment.NewLine;
        }

        if (differences.GetArrayLength() == 0)
        {
            return $"The version and {name} are the same.{Environment.NewLine}";
        }

        var text = new StringBuilder().AppendLine(CultureInfo.InvariantCulture, $"The version and {name} differ:");
        foreach (JsonElement difference in differences.EnumerateArray())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {difference.GetProperty("path").GetString()}");
            text.AppendLine(CultureInfo.InvariantCulture, $"    version: {CommandKit.TextOf(difference, "version")}");
            text.AppendLine(CultureInfo.InvariantCulture, $"    {side + ":",-8} {CommandKit.TextOf(difference, "other")}");
        }

        return text.ToString();
    }

    // A command that reads one version and writes its answer.
    private static RouteCommand One(CommandKit kit, string name, string description, string route, Func<ParseResult, string, Task> write)
    {
        var id = StationsCommand.IdArgument();
        var number = NumberArgument();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(name, description, $"GET {route}") { id, number }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string path = StudioClient.PathOf(route, parsed.GetValue(id)!, parsed.GetValue(number).ToString(CultureInfo.InvariantCulture));
            await write(parsed, await client.GetAsync(path, cancel));
        });
        return command;
    }

    private static Argument<int> NumberArgument() => new("number") { Description = "The version's number, as DataRelay stations versions list shows it." };
}
