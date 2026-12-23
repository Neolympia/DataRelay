using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// The tools that read, each against its route, asked with the same key on a
// studio holding one saved station. With no PLC or SQL Server here, the
// browse and signature tools are compared on their refusals; their answers
// come from the same StationAnswers methods as the routes'.
public sealed class McpReadToolsTest : McpToolTest
{
    // Each tool that reads, the arguments it is called with, and the route
    // asked the same thing.
    public static TheoryData<string, string, string> Reads => new()
    {
        { "read_configuration", "{}", "/api/configuration" },
        { "list_stations", "{}", "/api/stations" },
        { "read_station", """{"id":"line1"}""", "/api/stations/line1" },
        { "compare_station", """{"id":"line1"}""", "/api/stations/line1/compare" },
        { "list_station_versions", """{"id":"line1"}""", "/api/stations/line1/versions" },
        { "read_station_version", """{"id":"line1","number":1}""", "/api/stations/line1/versions/1" },
        { "compare_station_version", """{"id":"line1","number":1}""", "/api/stations/line1/versions/1/compare" },
        { "read_four_eyes", "{}", "/api/four-eyes" },
        { "read_catalog", "{}", "/api/catalog" },
        { "read_transaction_schema", "{}", "/api/schema/transaction" },
        { "read_transaction_schema", """{"controller":"Test"}""", "/api/schema/transaction?controller=Test" },
        { "list_plcs", "{}", "/api/plcs" },
        { "read_device_search", "{}", "/api/search" },
        { "list_plc_certificates", "{}", "/api/certificates" },
        { "list_own_certificates", "{}", "/api/certificates/own" },
        { "list_credentials", "{}", "/api/credentials" },
        { "list_database_standings", "{}", "/api/credentials/standings" },
        { "list_users", "{}", "/api/users" },
        { "read_audit", """{"limit":5,"action":"StationSaved"}""", "/api/audit?limit=5&action=StationSaved" },
        { "read_audit", """{"limit":1}""", "/api/audit?limit=1" },
        { "verify_audit", "{}", "/api/audit/verify" },
        { "read_audit_copy", "{}", "/api/audit-copy" },
        { "read_key_copy", "{}", "/api/key-copy" },
        { "read_snapshot", "{}", "/api/snapshot" },
        { "read_key_passwords", "{}", "/api/key-passwords" },
    };

    // The reads whose route says no, and the arguments that make it.
    public static TheoryData<string, string, string> Refused => new()
    {
        { "read_station", """{"id":"nowhere"}""", "/api/stations/nowhere" },
        { "compare_station", """{"id":"nowhere"}""", "/api/stations/nowhere/compare" },
        { "list_station_versions", """{"id":"nowhere"}""", "/api/stations/nowhere/versions" },
        { "read_station_version", """{"id":"line1","number":2}""", "/api/stations/line1/versions/2" },
        { "compare_station_version", """{"id":"line1","number":2}""", "/api/stations/line1/versions/2/compare" },
        { "read_procedure_signature", """{"id":"line1","procedure":"dbo.Report"}""", "/api/stations/line1/signature?procedure=dbo.Report" },
        { "browse_plc", """{"id":"nowhere"}""", "/api/plcs/nowhere/children" },
        { "read_audit", """{"from":"yesterday"}""", "/api/audit?from=yesterday" },
        { "read_audit", """{"action":"Bogus"}""", "/api/audit?action=Bogus" },
        { "read_audit", """{"limit":"many"}""", "/api/audit?limit=many" },
        { "read_procedure_signature", """{"id":"line1"}""", "/api/stations/line1/signature" },
        { "read_transaction_schema", """{"controller":"test"}""", "/api/schema/transaction?controller=test" },
    };

    // A tool that reads answers the very JSON its route answers to the same
    // key, field for field and written the same way. Otherwise an AI would
    // read a station, an account or the audit log otherwise than the page
    // shows it, and a field the route gains would quietly miss from MCP.
    [Theory]
    [MemberData(nameof(Reads))]
    public async Task AReadTool_AnswersWhatItsRouteAnswers(string tool, string arguments, string route)
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, "GET", route);

        await AssertAnsweredAlikeAsync(result, api);
    }

    // Where the route says no, the tool answers with an error that carries
    // the route's status and its refusal as it is (code, English message,
    // values), null where the route sends no body; an argument missing or
    // that does not read as its type is refused by its name on both. So an
    // AI reads the very reason a person's page translates and debugs from
    // the same answer, rather than from a generic failure only MCP gives.
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task AReadTool_RefusesAsItsRouteRefuses(string tool, string arguments, string route)
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, "GET", route);

        await AssertRefusedAlikeAsync(result, api);
    }

    // A tool called without an argument it requires answers 400 with the
    // refusal request.invalid naming it, as a route answers a parameter it
    // misses, rather than the SDK's bare "An error occurred".
    [Fact]
    public async Task AToolWithoutARequiredArgument_IsRefusedByItsName()
    {
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(await KeyAsync()));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        CallToolResult result = await client.CallToolAsync("read_station", cancellationToken: Ct);
        using JsonDocument error = JsonDocument.Parse(Text(result));

        Assert.True(result.IsError);
        Assert.Equal(400, error.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("request.invalid", error.RootElement.GetProperty("refusal").GetProperty("code").GetString());
        Assert.Equal("id", error.RootElement.GetProperty("refusal").GetProperty("values").GetProperty("parameter").GetString());
    }

    // A log that cannot be read is refused by a tool as by its route: 503
    // and audit.unavailable, through the same translation AuditGuard makes,
    // since the SDK catches what a tool throws before any middleware sees it
    // and would answer a bare "An error occurred".
    [Fact]
    public async Task AnUnreadableLog_IsRefusedByTheToolAsByItsRoute()
    {
        JsonElement key = await KeyAsync();
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
        await File.WriteAllBytesAsync(Host.Seal.KeyFile!, [1, 2, 3], Ct);

        CallToolResult result = await client.CallToolAsync("read_audit", cancellationToken: Ct);
        HttpResponseMessage api = await Host.WithKey(key).GetAsync("/api/audit", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, api.StatusCode);
        await AssertRefusedAlikeAsync(result, api);
    }

    // Every argument a tool shows its client is one it describes: a service
    // the server does not hold is offered to the AI as an argument to fill,
    // undescribed, and the tool fails once called.
    [Fact]
    public async Task EveryToolArgument_IsDescribed()
    {
        IList<McpClientTool> tools = await ToolsAsync();

        Assert.All(
            tools.SelectMany(tool => tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(argument => (tool.Name, argument))),
            each => Assert.True(each.argument.Value.TryGetProperty("description", out _), $"{each.Name}: {each.argument.Name}"));
    }
}
