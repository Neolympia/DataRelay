using System.Net;
using System.Text.Json;
using DataRelay.Contracts;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// The tools that change the line, each against its route, with the same key.
// With no PLC or SQL Server here, the length tool is compared on its
// refusals; its answer comes from the same StationAnswers method as the
// route's.
public sealed class McpLineToolsTest : McpToolTest
{
    // Each change refused, the tool's arguments and the route asked the same.
    public static TheoryData<string, string, string, string, string?> Refused => new()
    {
        { "create_station", "{}", "POST", "/api/stations", "{}" },
        { "save_station", """{"id":"line1","station":"not a station","stamp":null}""", "PUT", "/api/stations/line1", "\"not a station\"" },
        { "save_station", $$"""{"id":"line1","station":{{Station()}},"stamp":"of another file"}""", "PUT", "/api/stations/line1?stamp=of%20another%20file", Station() },
        { "delete_station", """{"id":"line1"}""", "POST", "/api/stations/line1/delete", "{}" },
        { "delete_station", """{"id":"nowhere","reason":"gone"}""", "POST", "/api/stations/nowhere/delete", """{"reason":"gone"}""" },
        { "apply_station", """{"id":"line1"}""", "POST", "/api/stations/line1/apply", "{}" },
        { "apply_station", """{"id":"line1","reason":"go"}""", "POST", "/api/stations/line1/apply", """{"reason":"go"}""" },
        { "apply_station", """{"id":"line1","reason":"go","stamp":"of another file"}""", "POST", "/api/stations/line1/apply", """{"reason":"go","stamp":"of another file"}""" },
        { "apply_station_version", """{"id":"line1","number":1}""", "POST", "/api/stations/line1/versions/1/apply", "{}" },
        { "apply_station_version", """{"id":"line1","number":2,"reason":"back"}""", "POST", "/api/stations/line1/versions/2/apply", """{"reason":"back"}""" },
        { "take_station_offline", """{"name":"line1","reason":"stop"}""", "POST", "/api/online/line1/take-offline", """{"reason":"stop"}""" },
        { "retry_station", """{"name":"nowhere"}""", "POST", "/api/online/nowhere/retry", null },
        { "find_string_length", """{"id":"line1"}""", "POST", "/api/plcs/line1/length", "{}" },
        { "find_string_length", """{"id":"nowhere","address":"ns=3;s=x"}""", "POST", "/api/plcs/nowhere/length", """{"address":"ns=3;s=x"}""" },
        { "start_device_search", """{"ranges":[{"first":"10.0.0.2","last":"10.0.0.1"}]}""", "POST", "/api/search", """{"ranges":[{"first":"10.0.0.2","last":"10.0.0.1"}]}""" },
        { "trust_plc_certificate", """{"thumbprint":"00"}""", "POST", "/api/certificates/00/trust", "{}" },
        { "distrust_plc_certificate", """{"thumbprint":"00"}""", "POST", "/api/certificates/00/distrust", "{}" },
        { "discard_plc_certificate", """{"thumbprint":"00","reason":"x"}""", "POST", "/api/certificates/00/discard", """{"reason":"x"}""" },
        { "check_credential", """{"name":"Absent"}""", "POST", "/api/credentials/Absent/check", null },
        { "remove_credential", """{"name":"Absent"}""", "DELETE", "/api/credentials/Absent", null },
    };

    // The changes that give the same answer however often they are made,
    // made first by the tool and then by the route.
    public static TheoryData<string, string, string, string, string> Repeatable => new()
    {
        { "stop_device_search", "{}", "POST", "/api/search/stop", "{}" },
        { "save_station", $$"""{"id":"line1","station":{{Station()}},"stamp":null}""", "PUT", "/api/stations/line1", Station() },
    };

    // Where the route says no, the tool answers with an error that carries
    // the route's status and its body as it is: the refusal (code, English
    // message, values), null where the route sends no body, or the station's
    // errors and warnings, which the route sends whatever happened. So an AI
    // that changes the line reads the very reason a person's page translates.
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task AChangeTool_RefusesAsItsRouteRefuses(string tool, string arguments, string method, string route, string? body)
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, method, route, body);

        await AssertRefusedAlikeAsync(result, api);
    }

    // A change made through its tool answers the very JSON its route answers
    // to the same change: an AI reads a saved station's problems as the page
    // reads them.
    [Theory]
    [MemberData(nameof(Repeatable))]
    public async Task AChangeTool_AnswersWhatItsRouteAnswers(string tool, string arguments, string method, string route, string body)
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, method, route, body);

        await AssertAnsweredAlikeAsync(result, api);
    }

    // A change made through MCP is done and goes into the audit log under
    // the key's account, through MCP and with that key's id, as a person's
    // under their name; a route that answers no body has its tool answer
    // null. Otherwise the log could not tell what an AI changed from what a
    // person did, nor which key it held.
    [Fact]
    public async Task AChangeThroughMcp_IsDone_AndLoggedAsMcps()
    {
        JsonElement key = await KeyAsync();
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
        string thumbprint = RefuseCertificate();

        CallToolResult created = await client.CallToolAsync("create_station", Arguments("""{"name":"Press","endpoint":"press","controller":"Test"}"""), cancellationToken: Ct);
        string id = JsonElement.Parse(Text(created)).GetProperty("id").GetString()!;
        CallToolResult deleted = await client.CallToolAsync("delete_station", Arguments($$"""{"id":"{{id}}","reason":"made by mistake"}"""), cancellationToken: Ct);
        CallToolResult trusted = await client.CallToolAsync("trust_plc_certificate", Arguments($$"""{"thumbprint":"{{thumbprint}}"}"""), cancellationToken: Ct);
        JsonElement audit = await Host.WithKey(key).GetFromJsonAsync<JsonElement>("/api/audit?limit=3", Ct);

        Assert.All([created, deleted, trusted], result => Assert.NotEqual(true, result.IsError));
        Assert.Equal("null", Text(trusted));
        Assert.Equal(HttpStatusCode.NotFound, (await Host.WithKey(key).GetAsync($"/api/stations/{id}", Ct)).StatusCode);
        Assert.Equal(
            ["CertificateTrusted", "StationDeleted", "StationSaved"],
            audit.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("entry").GetProperty("action").GetString()));
        Assert.All(audit.GetProperty("entries").EnumerateArray(), entry =>
        {
            Assert.Equal("Assistant", entry.GetProperty("entry").GetProperty("actor").GetProperty("name").GetString());
            Assert.Equal($"mcp:{key.GetProperty("id").GetString()}", entry.GetProperty("entry").GetProperty("actor").GetProperty("via").GetString());
        });
    }

    // Every tool that changes something tells its client whether it
    // overwrites or removes, whether asking twice does more than once, and
    // whether it reaches equipment outside DataRelay, rather than leaving
    // the client to guess: the client asks a person
    // before a destructive change on those words.
    [Fact]
    public async Task EveryChangeTool_SaysWhetherItDestroys_AndWhetherItRepeats()
    {
        IList<McpClientTool> tools = await ToolsAsync();

        Assert.All(
            tools.Where(tool => tool.ProtocolTool.Annotations?.ReadOnlyHint != true),
            tool =>
            {
                Assert.NotNull(tool.ProtocolTool.Annotations?.DestructiveHint);
                Assert.NotNull(tool.ProtocolTool.Annotations?.IdempotentHint);
                Assert.NotNull(tool.ProtocolTool.Annotations?.OpenWorldHint);
            });
        Assert.Contains(tools, tool => tool.ProtocolTool.Annotations?.ReadOnlyHint != true);
    }

    private static string Station() => StationConfigJson.Serialize(TestStation.Config().UsingCredential("McpUnset"));

    // As the protocol parks a PLC it refused.
    private string RefuseCertificate() => Host.Certificates.Park("press");
}
