using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Commands;

// DataRelay plcs: the PLCs of the saved stations, as the transaction editor
// offers them to pick tags from, a level of one's tree, and a text's declared
// length, for whoever writes a station's file by hand.
public static class PlcsCommand
{
    private const string Path = "/api/plcs";
    private const string ChildrenRoute = "/api/plcs/{id}/children";
    private const string LengthRoute = "/api/plcs/{id}/length";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("plcs", "List the stations' PLCs, browse one's tags, or find a text's declared length.")
        {
            kit.Reads("list", "List the PLCs of the saved stations and whether each can be reached.", Path, answer => string.Concat(answer.GetProperty("plcs").EnumerateArray().Select(Plc))),
            Browse(kit), Length(kit)
        };
    }

    private static string Plc(JsonElement plc) =>
        $"{plc.GetProperty("id").GetString()}  {CommandKit.TextOf(plc, "name")}  {CommandKit.TextOf(plc, "endpoint")}  {plc.GetProperty("state").GetString()}{Environment.NewLine}";

    private static RouteCommand Browse(CommandKit kit)
    {
        var id = IdArgument();
        var address = new Option<string>("--address") { Description = "The node whose children to list, as an earlier listing wrote it; the top of the tree when left out." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("browse", "List one level of a PLC's tree: each node's address and type.", $"GET {ChildrenRoute}") { id, address }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string path = StudioClient.PathOf(ChildrenRoute, parsed.GetValue(id)!);
            if (parsed.GetValue(address) is { } node)
            {
                path += $"?address={Uri.EscapeDataString(node)}";
            }

            await kit.WriteAsync(parsed, await client.GetAsync(path, cancel), Children);
        });
        return command;
    }

    private static string Children(JsonElement answer)
    {
        var text = new StringBuilder();
        foreach (JsonElement node in answer.GetProperty("nodes").EnumerateArray())
        {
            text.Append(CultureInfo.InvariantCulture, $"{CommandKit.TextOf(node, "address")}  {node.GetProperty("kind").GetString()}");
            if (node.TryGetProperty("typeName", out JsonElement type) && type.ValueKind == JsonValueKind.String)
            {
                text.Append(CultureInfo.InvariantCulture, $"  {type.GetString()}");
            }

            if (node.TryGetProperty("maxLength", out JsonElement length) && length.ValueKind == JsonValueKind.Number)
            {
                text.Append(CultureInfo.InvariantCulture, $"  length {length.GetInt32()}");
            }

            if (node.TryGetProperty("elements", out JsonElement elements) && elements.ValueKind == JsonValueKind.Number)
            {
                text.Append(CultureInfo.InvariantCulture, $"  {elements.GetInt32()} elements");
            }

            text.AppendLine(node.GetProperty("expandable").GetBoolean() ? "  +" : "");
        }

        if (answer.GetProperty("truncated").GetBoolean())
        {
            text.AppendLine("The PLC has more nodes here than are listed.");
        }

        return text.ToString();
    }

    // Found by writes the PLC refuses: it reaches the plant, so the route
    // asks for the right to operate the stations too.
    private static RouteCommand Length(CommandKit kit)
    {
        var id = IdArgument();
        var address = new Argument<string>("address") { Description = "The text variable's address, as DataRelay plcs browse wrote it." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "length",
            "Find a text variable's declared length by writes the PLC refuses; it writes to the PLC.",
            $"POST {LengthRoute}") { id, address }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string path = StudioClient.PathOf(LengthRoute, parsed.GetValue(id)!);
            await kit.WriteAsync(parsed, await client.PostAsync(path, new StationEndpoints.LengthRequest(parsed.GetValue(address)), cancel), answer =>
                $"{answer.GetProperty("length").GetInt32()}{Environment.NewLine}");
        });
        return command;
    }

    private static Argument<string> IdArgument() => new("id") { Description = "The PLC's id, as DataRelay plcs list shows it." };
}
