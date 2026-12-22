using System.Text.Json;
using System.Text.Json.Nodes;
using CsCheck;
using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Tests.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;
using Role = DataRelay.WebStudio.Access.Role;

namespace DataRelay.WebStudio.Tests.Mcp;

// What an AI passes to a tool is whatever it made of the tool's schema:
// arguments of the wrong kind, at an edge, missing or many times over.
[Collection(PropertyTests.Name)]
public sealed class McpArgumentFuzzTest : McpToolTest
{
    // Whatever arguments a tool is called with, edited from ones its own
    // schema describes, the tool answers as its route does: the route's
    // answer, or an error carrying the route's status and its refusal, or,
    // for a change made by a person, the link to the page; never the SDK's
    // bare "An error occurred" nor another protocol error. Either of those
    // would leave the AI guessing what to fix, where a person on the page is
    // told. Every tool is tried, with a key that may call each, the
    // dictionary of the aliases open, so each call goes past the checks of
    // who may call it and what is there to call.
    [Fact]
    public async Task AnyArguments_AreAnsweredAsTheRouteAnswers()
    {
        Host.Service<LogAliases>().Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal));
        JsonElement key = await StudioHost.NewServiceKeyAsync(Admin, "Everything", nameof(Role.Administrator));
        await RouteAsync(key, "PUT", "/api/stations/line1", DataRelay.Testing.TestStation.Json());
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
        List<string> failures = [];

        foreach (McpClientTool tool in await client.ListToolsAsync(cancellationToken: Ct))
        {
            string seed = Seed(tool.ProtocolTool.InputSchema).ToJsonString();
            try
            {
                await JsonFuzz.Edited([seed]).SampleAsync(async edited =>
                {
                    if (Called(edited) is not { } arguments)
                    {
                        return;
                    }

                    CallToolResult result;
                    try
                    {
                        result = await client.CallToolAsync(tool.Name, arguments, cancellationToken: Ct);
                    }
                    catch (UrlElicitationRequiredException)
                    {
                        return;
                    }

                    string text = Text(result);
                    Assert.True(result.IsError != true || IsRouteError(text), text);
                }, iter: 60, threads: 1);
            }
            catch (CsCheckException ex)
            {
                failures.Add($"{tool.Name}: {ex.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // Arguments as the schema describes them: every property, each a value of
    // its type, the first of its values where it lists them.
    private static JsonNode Seed(JsonElement schema)
    {
        if (schema.TryGetProperty("enum", out JsonElement values) && values.GetArrayLength() > 0)
        {
            return JsonNode.Parse(values[0].GetRawText())!;
        }

        string? type = schema.TryGetProperty("type", out JsonElement kind)
            ? kind.ValueKind == JsonValueKind.Array ? kind.EnumerateArray().Select(each => each.GetString()).FirstOrDefault(each => each != "null") : kind.GetString()
            : null;
        return type switch
        {
            "object" => new JsonObject(schema.TryGetProperty("properties", out JsonElement properties)
                ? properties.EnumerateObject().Select(property => KeyValuePair.Create(property.Name, (JsonNode?)Seed(property.Value)))
                : []),
            "array" => new JsonArray(schema.TryGetProperty("items", out JsonElement items) ? Seed(items) : JsonValue.Create("line1")),
            "integer" or "number" => JsonValue.Create(1),
            "boolean" => JsonValue.Create(true),
            _ => JsonValue.Create("line1"),
        };
    }

    // The arguments a client sends: an object, its values each as it is; a
    // text no longer JSON, or no object, is the SDK's to refuse.
    private static Dictionary<string, object?>? Called(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(text) is { ValueKind: JsonValueKind.Object } arguments
                ? arguments.EnumerateObject().ToDictionary(argument => argument.Name, argument => (object?)argument.Value.Clone())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A tool error as ToolReply writes one: the route's status beside its
    // refusal or its answer.
    private static bool IsRouteError(string text)
    {
        try
        {
            using var error = JsonDocument.Parse(text);
            return error.RootElement.TryGetProperty("status", out JsonElement status) && status.ValueKind == JsonValueKind.Number;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
