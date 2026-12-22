using System.Net;
using System.Text.Json;
using DataRelay.Engine.Logs;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// The changes made on the page, which their tools link to, and the one
// change of the snapshot made through a tool.
public sealed class McpPageToolsTest : McpToolTest
{
    // Each change that takes a secret or a file, with the page's section it
    // is made in.
    public static TheoryData<string, string> OnThePage => new()
    {
        { "export_key_copy", "backup" },
        { "export_snapshot", "backup" },
        { "import_snapshot", "backup" },
        { "turn_on_key_passwords", "backup" },
        { "turn_off_key_passwords", "backup" },
        { "create_user", "users" },
        { "set_user_password", "users" },
        { "set_credential", "stations" },
    };

    // A change that takes a password, a connection string or a file answers
    // with a URL elicitation: one link to the page's section where a person
    // makes it, at the very address the client called, also written in the
    // error's message for a client that does not know URL elicitation; and
    // nothing is changed nor recorded. Otherwise the secret would pass
    // through the model's context, the AI would be left with no way to the
    // change, or the link could point away from the address called.
    [Theory]
    [MemberData(nameof(OnThePage))]
    public async Task AChangeWithASecret_LinksToItsPage_AndChangesNothing(string tool, string view)
    {
        JsonElement key = await KeyAsync();
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
        int before = await EntriesAsync(key);

        UrlElicitationRequiredException asked = await Assert.ThrowsAsync<UrlElicitationRequiredException>(
            async () => await client.CallToolAsync(tool, cancellationToken: Ct));

        string url = $"{Host.WithKey(key).BaseAddress!.GetLeftPart(UriPartial.Authority)}/#/{view}";
        ElicitRequestParams elicitation = Assert.Single(asked.Elicitations);
        Assert.Equal("url", elicitation.Mode);
        Assert.Equal(url, elicitation.Url);
        Assert.False(string.IsNullOrEmpty(elicitation.ElicitationId));
        Assert.Contains(url, asked.Message, StringComparison.Ordinal);
        Assert.Equal(before, await EntriesAsync(key));
    }

    // A tool that sends a person to the page writes no warning nor error in
    // the studio's logs, with the aliases begun as on every start whose key
    // opens. Otherwise every link given would read as a failure of the
    // server, and whoever watches the logs would learn to skip them.
    [Fact]
    public async Task ALinkGiven_LogsNoFailure()
    {
        Host.Service<LogAliases>().Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal));
        using var captured = new CapturedLogs();
        Host.Service<ILoggerFactory>().AddProvider(captured);
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(await KeyAsync()));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        await Assert.ThrowsAsync<UrlElicitationRequiredException>(async () => await client.CallToolAsync("export_snapshot", cancellationToken: Ct));

        Assert.DoesNotContain(captured.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    // With no snapshot waiting, discarding one is refused by the tool with
    // the route's status and refusal, so an AI reads the reason a person's
    // page translates.
    [Fact]
    public async Task CancellingNoSnapshot_IsRefusedAsByItsRoute()
    {
        (CallToolResult result, HttpResponseMessage api) = await BothAsync("cancel_snapshot_restore", "{}", "POST", "/api/snapshot/cancel");

        await AssertRefusedAlikeAsync(result, api);
    }

    // A snapshot waiting for the next start is discarded through its tool,
    // and the audit log records it under the key's account through MCP.
    // Otherwise a restore an AI stopped would not show who stopped it.
    [Fact]
    public async Task ASnapshotWaiting_IsDiscardedThroughMcp_AndLogged()
    {
        JsonElement key = await KeyAsync();
        HttpResponseMessage exported = await RouteAsync(key, "POST", "/api/snapshot/export", "{}");
        string file = Convert.ToBase64String(await exported.Content.ReadAsByteArrayAsync(Ct));
        HttpResponseMessage imported = await RouteAsync(key, "POST", "/api/snapshot/import", JsonSerializer.Serialize(new { file }));
        await using HttpClientTransport transport = McpConnection.Transport(Host.WithKey(key));
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        CallToolResult result = await client.CallToolAsync("cancel_snapshot_restore", cancellationToken: Ct);
        JsonElement status = await Host.WithKey(key).GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
        JsonElement audit = await Host.WithKey(key).GetFromJsonAsync<JsonElement>("/api/audit?action=SnapshotRestoreCancelled", Ct);

        Assert.Equal(HttpStatusCode.OK, exported.StatusCode);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal("null", Text(result));
        Assert.Equal(JsonValueKind.Null, status.GetProperty("pending").ValueKind);
        Assert.Equal(
            $"mcp:{key.GetProperty("id").GetString()}",
            Assert.Single(audit.GetProperty("entries").EnumerateArray()).GetProperty("entry").GetProperty("actor").GetProperty("via").GetString());
    }

    private async Task<int> EntriesAsync(JsonElement key) =>
        (await Host.WithKey(key).GetFromJsonAsync<JsonElement>("/api/audit", Ct)).GetProperty("entries").GetArrayLength();
}
