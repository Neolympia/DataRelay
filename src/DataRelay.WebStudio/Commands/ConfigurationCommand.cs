using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DataRelay.WebStudio.Commands;

// DataRelay configuration: the stations' folder, and the files left out when
// the process started.
public static class ConfigurationCommand
{
    private const string Path = "/api/configuration";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return kit.Reads("configuration", "Show the stations' folder and the station files left out when DataRelay started.", Path, Text);
    }

    private static string Text(JsonElement answer)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Stations folder: {answer.GetProperty("path").GetString()}");
        JsonElement[] problems = [.. answer.GetProperty("problems").EnumerateArray()];
        if (problems.Length == 0)
        {
            text.AppendLine("Every station file was read at the start.");
            return text.ToString();
        }

        text.AppendLine("Left out at the start:");
        foreach (JsonElement problem in problems)
        {
            string? field = problem.GetProperty("field").GetString();
            text.AppendLine(CultureInfo.InvariantCulture, $"  {problem.GetProperty("file").GetString()}{(string.IsNullOrEmpty(field) ? "" : $" ({field})")}: {problem.GetProperty("message").GetString()}");
        }

        return text.ToString();
    }
}
