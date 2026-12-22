using System.Net;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// The routes' arguments that will not bind, asked with a key that may call
// each route.
public sealed class MalformedGuardTest : AdminSessionTest
{
    // A request, its body (none for a GET), and the parameter at fault.
    public static TheoryData<string, string, string?, string> Unbindable => new()
    {
        { "GET", "/api/audit?from=yesterday", null, "from" },
        { "GET", "/api/audit?action=Bogus", null, "action" },
        { "GET", "/api/audit?limit=many", null, "limit" },
        { "POST", "/api/users/services", "not json", "body" },
        { "POST", "/api/users/services", "", "body" },
        { "POST", "/api/users/services", """{"name":"Robot","role":"Nobody"}""", "role" },
        { "POST", "/api/users/services", """{"name":7}""", "name" },
        { "POST", "/api/users/services", """{"name":tru""", "name" },
    };

    // An argument of a route missing, or that does not read as its type (a
    // query value, a JSON body), answers 400 with the refusal request.invalid
    // naming the parameter, or the body's field it fails within, where the
    // framework alone answers 400 with no body: whoever calls the API, an AI
    // through MCP among them, learns what to fix instead of guessing.
    [Theory]
    [MemberData(nameof(Unbindable))]
    public async Task AnArgumentThatWillNotBind_IsRefusedByItsName(string method, string route, string? body, string parameter)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        JsonElement key = await StudioHost.NewServiceKeyAsync(Admin, "Caller", "Administrator");

        HttpResponseMessage response = await Host.WithKey(key).SendAsync(request, Ct);
        using JsonDocument refusal = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("request.invalid", refusal.RootElement.GetProperty("code").GetString());
        Assert.Equal(parameter, refusal.RootElement.GetProperty("values").GetProperty("parameter").GetString());
    }
}
