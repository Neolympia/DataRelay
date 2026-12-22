using System.Net;
using System.Text.Json;
using DataRelay.Engine.Logs;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// The administration's tools, each against its route, with the same key.
public sealed class McpAdminToolsTest : McpToolTest
{
    // Each change refused, the tool's arguments and the route asked the same.
    public static TheoryData<string, string, string, string, string?> Refused => new()
    {
        { "create_service_account", "{}", "POST", "/api/users/services", "{}" },
        { "create_service_account", """{"name":"Assistant"}""", "POST", "/api/users/services", """{"name":"Assistant"}""" },
        { "create_service_account", """{"name":"Robot","role":"Nobody"}""", "POST", "/api/users/services", """{"name":"Robot","role":"Nobody"}""" },
        { "create_service_account", """{"name":"Robot","role":"Owner"}""", "POST", "/api/users/services", """{"name":"Robot","role":"Owner"}""" },
        { "set_user_access", """{"name":"nobody","role":"Observer"}""", "PUT", "/api/users/nobody/access", """{"role":"Observer"}""" },
        { "set_user_access", """{"name":"Admin","role":"Observer"}""", "PUT", "/api/users/Admin/access", """{"role":"Observer"}""" },
        { "delete_user", """{"name":"nobody"}""", "DELETE", "/api/users/nobody", null },
        { "create_api_key", """{"name":"nobody"}""", "POST", "/api/users/nobody/keys", "{}" },
        { "revoke_api_key", """{"name":"Assistant","id":"none"}""", "DELETE", "/api/users/Assistant/keys/none", null },
        { "translate_logs", """{"text":"alias-00000000"}""", "POST", "/api/aliases/translate", """{"text":"alias-00000000"}""" },
    };

    // The changes that give the same answer however often they are made,
    // made first by the tool and then by the route.
    public static TheoryData<string, string, string, string, string> Repeatable => new()
    {
        { "set_user_access", """{"name":"Helper","role":"Integrator","grants":["TranslateLogs"]}""", "PUT", "/api/users/Helper/access", """{"role":"Integrator","grants":["TranslateLogs"]}""" },
    };

    // Where the route says no, the tool answers with an error that carries
    // the route's status and its refusal as it is (code, English message,
    // values), null where the route sends no body; an argument that does not
    // read as its type is refused by its name on both. So an AI that
    // administers reads the very reason a person's page translates.
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task AnAdminTool_RefusesAsItsRouteRefuses(string tool, string arguments, string method, string route, string? body)
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, method, route, body);

        await AssertRefusedAlikeAsync(result, api);
    }

    // A change made through its tool answers the very JSON its route answers
    // to the same change: an AI reads an account as the page reads it.
    [Theory]
    [MemberData(nameof(Repeatable))]
    public async Task AnAdminTool_AnswersWhatItsRouteAnswers(string tool, string arguments, string method, string route, string body)
    {
        Assert.Equal(HttpStatusCode.OK, (await DataRelay.WebStudio.Tests.Hosting.StudioHost.PostAsync(Admin, "/api/users/services", new { name = "Helper" })).StatusCode);
        (CallToolResult result, HttpResponseMessage api) = await BothAsync(tool, arguments, method, route, body);

        await AssertAnsweredAlikeAsync(result, api);
    }

    // The administration done through MCP is done and goes into the audit
    // log under the key's account, through MCP and with that key's id; the
    // key a tool makes is given once in its answer and opens the studio,
    // and once revoked it no longer does. Otherwise the log could not tell
    // what an AI changed among the accounts, nor could an AI hand on a
    // service's key it made.
    [Fact]
    public async Task AdministrationThroughMcp_IsDone_AndLoggedAsMcps()
    {
        JsonElement key = await KeyAsync();
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        CallToolResult created = await client.CallToolAsync("create_service_account", Arguments("""{"name":"Robot","role":"Observer"}"""), cancellationToken: Ct);
        CallToolResult made = await client.CallToolAsync("create_api_key", Arguments("""{"name":"Robot","label":"line"}"""), cancellationToken: Ct);
        JsonElement robotKey = JsonElement.Parse(Text(made));
        HttpStatusCode withKey = (await Host.WithKey(robotKey).GetAsync("/api/stations", Ct)).StatusCode;
        CallToolResult revoked = await client.CallToolAsync("revoke_api_key", Arguments($$"""{"name":"Robot","id":"{{robotKey.GetProperty("id").GetString()}}"}"""), cancellationToken: Ct);
        HttpStatusCode afterRevoke = (await Host.WithKey(robotKey).GetAsync("/api/stations", Ct)).StatusCode;
        CallToolResult deleted = await client.CallToolAsync("delete_user", Arguments("""{"name":"Robot"}"""), cancellationToken: Ct);
        JsonElement audit = await Host.WithKey(key).GetFromJsonAsync<JsonElement>("/api/audit?limit=5", Ct);

        Assert.All([created, made, revoked, deleted], result => Assert.NotEqual(true, result.IsError));
        Assert.Equal(HttpStatusCode.OK, withKey);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke);
        Assert.Equal("null", Text(revoked));
        Assert.Equal("null", Text(deleted));
        Assert.Equal(
            ["AccountRemoved", "KeyRevoked", "KeyCreated", "AccountCreated"],
            audit.GetProperty("entries").EnumerateArray().Take(4).Select(entry => entry.GetProperty("entry").GetProperty("action").GetString()));
        Assert.All(audit.GetProperty("entries").EnumerateArray().Take(4), entry =>
        {
            Assert.Equal("Assistant", entry.GetProperty("entry").GetProperty("actor").GetProperty("name").GetString());
            Assert.Equal($"mcp:{key.GetProperty("id").GetString()}", entry.GetProperty("entry").GetProperty("actor").GetProperty("via").GetString());
        });
    }

    // Logs told back through MCP give the very text and count the route
    // gives, and each translation that tells an alias back is recorded under
    // the key's account, through MCP, naming the alias. Otherwise an AI could
    // read the plant's names out of the logs without the log knowing.
    [Fact]
    public async Task LogsToldBackThroughMcp_AnswerAsTheRoute_AndAreLogged()
    {
        LogAliases aliases = Host.Service<LogAliases>();
        aliases.Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal));
        aliases.Know("Press");
        string text = $"station {aliases.AliasOf("Press")} stopped";
        string body = JsonSerializer.Serialize(new { text });

        (CallToolResult result, HttpResponseMessage api) = await BothAsync("translate_logs", body, "POST", "/api/aliases/translate", body);
        JsonElement audit = await Host.WithKey(await KeyAsync()).GetFromJsonAsync<JsonElement>("/api/audit?action=LogsTranslated", Ct);

        await AssertAnsweredAlikeAsync(result, api);
        Assert.Contains($"{aliases.AliasOf("Press")} (Press)", Text(result), StringComparison.Ordinal);
        Assert.Contains(
            audit.GetProperty("entries").EnumerateArray(),
            entry => entry.GetProperty("entry").GetProperty("actor").GetProperty("via").GetString()!.StartsWith("mcp:", StringComparison.Ordinal)
                && entry.GetProperty("entry").GetProperty("detail").GetString() == aliases.AliasOf("Press"));
    }

    // No tool takes a password, a connection string or a file: a tool's
    // arguments pass through the model's context and its provider, where a
    // secret cannot be taken back, so those are given only on the studio's
    // page, which the tools of those changes link to.
    [Fact]
    public async Task NoTool_TakesASecret()
    {
        IList<McpClientTool> tools = await ToolsAsync();

        Assert.All(tools, tool =>
        {
            JsonElement properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
            Assert.DoesNotContain(
                properties.EnumerateObject(),
                property => property.Name.Contains("password", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Contains("connection", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Contains("secret", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Contains("file", StringComparison.OrdinalIgnoreCase)
                    || (tool.Name.Contains("credential", StringComparison.Ordinal) && property.Name == "value"));
        });
    }
}
