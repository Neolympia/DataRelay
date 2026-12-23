using System.Net;
using System.Text;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// A studio holding one saved station with one version, asked through MCP and
// through its routes with the same service key.
public abstract class McpToolTest : AdminSessionTest
{
    // The highest role a service may hold, which reaches every tool.
    protected const string Everything = "Administrator";

    // A service key that may do everything, after saving the station with it
    // and writing a version of it: applying one takes a credential nobody set.
    protected async Task<JsonElement> KeyAsync()
    {
        JsonElement key = await StudioHost.NewServiceKeyAsync(Admin, "Assistant", Everything);
        HttpResponseMessage save = await RouteAsync(key, "PUT", "/api/stations/line1", StationConfigJson.Serialize(TestStation.Config().UsingCredential("McpUnset")));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Host.Service<VersionFolder>().Write("line1", 1, new StationVersion(new VersionOrigin(DateTimeOffset.UnixEpoch, "Ada", "First run", null, "Bo"), StationConfigJson.Serialize(TestStation.Config())));
        return key;
    }

    // The tool called and its route asked the same thing, with one key.
    protected async Task<(CallToolResult Tool, HttpResponseMessage Route)> BothAsync(string tool, string arguments, string method, string route, string? body = null)
    {
        JsonElement key = await KeyAsync();
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        CallToolResult result = await client.CallToolAsync(tool, Arguments(arguments), cancellationToken: Ct);
        return (result, await RouteAsync(key, method, route, body));
    }

    protected async Task<IList<McpClientTool>> ToolsAsync()
    {
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(await KeyAsync()));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
        return await client.ListToolsAsync(cancellationToken: Ct);
    }

    // The tool's answer is the route's body, written the same way.
    protected static async Task AssertAnsweredAlikeAsync(CallToolResult result, HttpResponseMessage api)
    {
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(HttpStatusCode.OK, api.StatusCode);
        Assert.Equal(Normal(await api.Content.ReadAsStringAsync(Ct)), Normal(Text(result)));
    }

    // The route asked as the page asks it, with the studio's own header.
    protected async Task<HttpResponseMessage> RouteAsync(JsonElement key, string method, string route, string? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route)
        {
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json")
        };
        return await Host.WithKey(key).SendAsync(request, Ct);
    }

    // The tool's error carries the route's status and its body: the refusal,
    // null where the route sends none, or the answer a route sends whatever
    // happened.
    protected static async Task AssertRefusedAlikeAsync(CallToolResult result, HttpResponseMessage api)
    {
        string body = await api.Content.ReadAsStringAsync(Ct);
        using JsonDocument error = JsonDocument.Parse(Text(result));
        JsonElement carried = error.RootElement.TryGetProperty("answer", out JsonElement answer)
            ? answer
            : error.RootElement.GetProperty("refusal");

        Assert.True(result.IsError);
        Assert.True((int)api.StatusCode >= 400, $"{api.StatusCode}: {body}");
        Assert.Equal((int)api.StatusCode, error.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(body.Length == 0 ? "null" : Normal(body), Normal(carried.GetRawText()));
    }

    protected static Dictionary<string, object?> Arguments(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!.ToDictionary(pair => pair.Key, pair => (object?)pair.Value);

    protected static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    // The same JSON whatever the indentation.
    protected static string Normal(string json) => JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(json));
}
