using System.Net;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// What each route asks of whoever calls it, written here once more on
// purpose: the parity tests compare a route with its tool and its command,
// and pass when all change together.
public sealed class RouteAccessTest
{
    // Each route of the running studio, with the capabilities it asks for.
    private static readonly Dictionary<string, string> Expected = new(StringComparer.Ordinal)
    {
        ["* /hub/live/negotiate"] = "ViewState",
        ["* /hub/live"] = "ViewState",
        ["DELETE /api/audit-copy"] = "ManageAuditCopy",
        ["DELETE /api/credentials/{name}"] = "ManageCredentials",
        ["DELETE /api/users/{name}/keys/{id}"] = "ManageUsers",
        ["DELETE /api/users/{name}"] = "ManageUsers",
        ["GET /"] = "",
        ["GET /api/access"] = "",
        ["GET /api/audit-copy"] = "ViewAuditCopy",
        ["GET /api/audit/verify"] = "ReadAudit",
        ["GET /api/audit"] = "ReadAudit",
        ["GET /api/catalog/controllers/{name}/page.js"] = "",
        ["GET /api/catalog"] = "",
        ["GET /api/certificates/own"] = "ManageCertificates",
        ["GET /api/certificates"] = "ManageCertificates",
        ["GET /api/configuration"] = "ViewConfiguration",
        ["GET /api/credentials/standings"] = "ManageCredentials",
        ["GET /api/credentials"] = "ManageCredentials",
        ["GET /api/four-eyes"] = "ViewConfiguration",
        ["GET /api/key-copy"] = "ManageKeyCopy",
        ["GET /api/key-passwords"] = "ManageKeyPasswords",
        ["GET /api/plcs/{id}/children"] = "EditConfiguration",
        ["GET /api/plcs"] = "EditConfiguration",
        ["GET /api/schema/transaction"] = "ViewConfiguration",
        ["GET /api/search"] = "EditConfiguration",
        ["GET /api/snapshot"] = "TakeSnapshots",
        ["GET /api/state"] = "ViewState",
        ["GET /api/stations/{id}/compare"] = "ViewConfiguration",
        ["GET /api/stations/{id}/signature"] = "EditConfiguration",
        ["GET /api/stations/{id}/versions/{number}/compare"] = "ViewConfiguration",
        ["GET /api/stations/{id}/versions/{number}"] = "ViewConfiguration",
        ["GET /api/stations/{id}/versions"] = "ViewConfiguration",
        ["GET /api/stations/{id}"] = "ViewConfiguration",
        ["GET /api/stations"] = "ViewConfiguration",
        ["GET /api/users"] = "ManageUsers",
        ["GET /mcp"] = "",
        ["GET {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "",
        ["HEAD /"] = "",
        ["HEAD /mcp"] = "",
        ["HEAD {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "",
        ["POST /api/access/language"] = "",
        ["POST /api/access/motion"] = "",
        ["POST /api/access/password"] = "",
        ["POST /api/access/recover"] = "",
        ["POST /api/access/setup"] = "",
        ["POST /api/access/sign-in"] = "",
        ["POST /api/access/sign-out"] = "",
        ["POST /api/aliases/translate"] = "TranslateLogs",
        ["POST /api/certificates/{thumbprint}/discard"] = "ManageCertificates",
        ["POST /api/certificates/{thumbprint}/distrust"] = "ManageCertificates",
        ["POST /api/certificates/{thumbprint}/trust"] = "ManageCertificates",
        ["POST /api/credentials/check"] = "ManageCredentials",
        ["POST /api/credentials/{name}/check"] = "ManageCredentials",
        ["POST /api/first-start/restore"] = "",
        ["POST /api/four-eyes/off"] = "ManageFourEyes",
        ["POST /api/four-eyes/on"] = "ManageFourEyes",
        ["POST /api/key-copy/export"] = "ManageKeyCopy",
        ["POST /api/key-passwords/off"] = "ManageKeyPasswords",
        ["POST /api/key-passwords/on"] = "ManageKeyPasswords",
        ["POST /api/online/{name}/retry"] = "OperateStations",
        ["POST /api/online/{name}/take-offline"] = "ApplyConfiguration",
        ["POST /api/plcs/{id}/length"] = "EditConfiguration, OperateStations",
        ["POST /api/search/stop"] = "EditConfiguration",
        ["POST /api/search/knock"] = "EditConfiguration",
        ["POST /api/search"] = "EditConfiguration",
        ["POST /api/snapshot/cancel"] = "RestoreSnapshots",
        ["POST /api/snapshot/export"] = "TakeSnapshots",
        ["POST /api/snapshot/import"] = "RestoreSnapshots",
        ["POST /api/stations/{id}/apply"] = "ApplyConfiguration",
        ["POST /api/stations/{id}/approve"] = "ApproveStations",
        ["POST /api/stations/{id}/delete"] = "EditConfiguration",
        ["POST /api/stations/{id}/versions/{number}/apply"] = "ApplyConfiguration",
        ["POST /api/stations"] = "EditConfiguration",
        ["POST /api/users/services"] = "ManageUsers",
        ["POST /api/users/{name}/keys"] = "ManageUsers",
        ["POST /api/users/{name}/password"] = "ManageUsers",
        ["POST /api/users"] = "ManageUsers",
        ["POST /mcp"] = "",
        ["PUT /api/audit-copy"] = "ManageAuditCopy",
        ["PUT /api/credentials/{name}"] = "ManageCredentials",
        ["PUT /api/stations/{id}"] = "EditConfiguration",
        ["PUT /api/users/{name}/access"] = "ManageUsers",
    };

    // Every route of the running studio asks for exactly the capabilities
    // written above. A route opened to more people by mistake, its tool with
    // it, would let a role do what it must not.
    [Fact]
    public async Task EveryRoute_AsksForItsCapabilities()
    {
        IReadOnlyDictionary<string, string[]> routes = await StudioRoutes.AllAsync();

        Assert.Equal(
            Expected.Select(route => $"{route.Key}: {route.Value}").Order(StringComparer.Ordinal),
            routes.Select(route => $"{route.Key}: {string.Join(", ", route.Value)}").Order(StringComparer.Ordinal));
    }

    // Somebody not signed in is answered 401 by every route but those listed
    // here, the page's header sent: the page at its own address, which is
    // what asks for a name and password, the first page's state, signing out, the
    // first start's two ways out, which close with the first account, an
    // owner's recovery, which refuses everything outside the local channel,
    // and the MCP server's refusal of a stream. A route left open to
    // anybody would show or change the plant with no account behind it.
    [Fact]
    public async Task WithoutSigningIn_OnlyTheseRoutesAnswer()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        HttpClient client = host.NewClient();
        List<string> open = [];
        foreach (string route in Expected.Keys.Where(route => !route.Contains("nonfile", StringComparison.Ordinal)))
        {
            using HttpResponseMessage response = await SendAsync(client, route);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                open.Add(route);
            }
        }

        Assert.Equal((string[])["GET /", "GET /api/access", "GET /mcp", "HEAD /", "HEAD /mcp", "POST /api/access/recover", "POST /api/access/setup", "POST /api/access/sign-out", "POST /api/first-start/restore"], open.Order(StringComparer.Ordinal));
    }

    // Every route of the API, a read as much as a change, is refused without
    // the studio's header, even to somebody who may call it; only a
    // controller's script for the page, which the page loads with import(),
    // answers without. The page, the MCP server and the live channel are not
    // under the API: the last two have defences of their own. Without it, a
    // hostile page open in the same browser, or on another port of this host,
    // could send the request with the person's own session, and some reads
    // open a session on a PLC or go to the database.
    [Fact]
    public async Task EveryApiRoute_NeedsTheStudiosHeader()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        HttpClient client = host.ForeignPageOf(await host.SignedInAsync("Everything", "a long enough secret", Role.Owner));
        List<string> passed = [];
        foreach (string route in Expected.Keys)
        {
            if (!route.Split(' ', 2)[1].StartsWith("/api/", StringComparison.Ordinal) || route.EndsWith("/page.js", StringComparison.Ordinal))
            {
                continue;
            }

            using HttpResponseMessage response = await SendAsync(client, route);
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            if (response.StatusCode != HttpStatusCode.Forbidden || !body.Contains(StudioRequestsOnly.Header, StringComparison.Ordinal))
            {
                passed.Add($"{route}: {(int)response.StatusCode} {body}");
            }
        }

        Assert.Empty(passed);
    }

    // A key passes without the studio's header, since a browser never adds a
    // key by itself; a Basic Authorization, which a browser does add once a
    // proxy in front asked for it, does not. Risk: an external system turned
    // away for want of a header meant for browsers, or a proxy's password
    // standing in for the studio's header.
    [Fact]
    public async Task AKey_PassesWithoutTheHeader_ABasicPasswordDoesNot()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        HttpClient admin = await host.AdminAsync();
        HttpClient key = host.WithKey(await StudioHost.NewServiceKeyAsync(admin, "Mes"));
        key.DefaultRequestHeaders.Remove(StudioRequestsOnly.Header);
        HttpClient basic = host.ForeignPageOf(host.NewClient());
        basic.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", "cHJveHk6cGFzc3dvcmQ=");

        using HttpResponseMessage state = await key.GetAsync("/api/state", TestContext.Current.CancellationToken);
        using HttpResponseMessage refused = await basic.GetAsync("/api/access", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, state.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    // The route called with its parameters named after themselves, and an
    // empty object where a body may go.
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string route)
    {
        string[] parts = route.Split(' ', 2);
        string method = parts[0] == "*" ? "POST" : parts[0];
        using var request = new HttpRequestMessage(new HttpMethod(method), parts[1].Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal));
        if (method is "POST" or "PUT")
        {
            request.Content = JsonContent.Create(new { });
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
