using System.Globalization;
using System.Text.Json;

namespace DataRelay.WebStudio.Commands;

// DataRelay four-eyes: whether a station's saved file needs a second person
// before it is applied, and turning that on or off.
public static class FourEyesCommand
{
    private const string Path = "/api/four-eyes";
    private const string OnPath = "/api/four-eyes/on";
    private const string OffPath = "/api/four-eyes/off";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("four-eyes", "Whether a station's saved file has to be approved by a second person before it is applied; turn it on or off.")
        {
            kit.Reads("show", "Say whether four eyes are on, and how many people can approve.", Path, Text),
            Change(kit, "on", OnPath, "From now on, a station's saved file is applied only once somebody who did not save it has approved it."),
            Change(kit, "off", OffPath, "From now on, whoever can apply a station's saved file does so alone.")
        };
    }

    private static RouteCommand Change(CommandKit kit, string name, string path, string description)
    {
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(name, description, $"POST {path}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await kit.WriteAsync(parsed, await client.PostAsync(path, null, cancel), Text);
        });
        return command;
    }

    private static string Text(JsonElement view)
    {
        int approvers = view.GetProperty("approvers").GetInt32();
        string on = view.GetProperty("on").GetBoolean()
            ? "Four eyes are on: a station's saved file is applied only once somebody who did not save it has approved it."
            : "Four eyes are off: whoever can apply a station's saved file does so alone.";
        string few = approvers < 2 ? " With fewer than two, whoever of them saves a station has nobody to approve it." : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{on}{Environment.NewLine}People who can approve: {approvers}.{few}{Environment.NewLine}");
    }
}
