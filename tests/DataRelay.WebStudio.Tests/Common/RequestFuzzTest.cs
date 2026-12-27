using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// What reaches a route's body is whatever a page, a script or an AI sent:
// JSON edited from what the page sends, cut short, with fields of the wrong
// kind, at an edge or missing.
[Collection(PropertyTests.Name)]
public sealed class RequestFuzzTest : AdminSessionTest
{
    private const string Password = StudioHost.AdminPassword;

    private const string CopyPassword = "Forno linea 3: pressa ferma!";

    private const string Reason = """{"reason":"Commissioning of line 3"}""";

    // Each route that reads a body, the path it is asked on and a body it
    // takes, as the page sends it; in the order they are tried, so that each
    // finds what it works on: the station saved before it is applied, the key
    // passwords turned on before off, the caller's own password last, since
    // changing it may close the session the others use. A certificate's
    // thumbprint and a snapshot are made by the test.
    private static readonly (string Route, string Path, string Body)[] Seeds =
    [
        ("PUT /api/credentials/{name}", "/api/credentials/plant", """{"provider":"test","value":"sql01;Plant;dr;UnaPasswordRiconoscibile"}"""),
        ("POST /api/credentials/check", "/api/credentials/check", """{"provider":"test","server":"sql01","database":"Plant","login":"dr","password":"UnaPasswordRiconoscibile","trustCertificate":true}"""),
        ("PUT /api/stations/{id}", "/api/stations/line1", DataRelay.Testing.TestStation.Json()),
        ("POST /api/stations", "/api/stations", """{"name":"Line9","endpoint":"opc.tcp://10.9.0.1:4840","controller":"Test"}"""),
        ("POST /api/plcs/{id}/length", "/api/plcs/line1/length", """{"address":"Plc/Text"}"""),
        ("POST /api/stations/{id}/approve", "/api/stations/line1/approve", """{"stamp":"0123456789abcdef"}"""),
        ("POST /api/stations/{id}/apply", "/api/stations/line1/apply", """{"reason":"Commissioning","stamp":"0123456789abcdef"}"""),
        ("POST /api/stations/{id}/versions/{number}/apply", "/api/stations/line1/versions/1/apply", Reason),
        ("POST /api/online/{name}/take-offline", "/api/online/Line1/take-offline", Reason),
        ("POST /api/certificates/{thumbprint}/trust", "/api/certificates/@thumbprint/trust", Reason),
        ("POST /api/certificates/{thumbprint}/distrust", "/api/certificates/@thumbprint/distrust", Reason),
        ("POST /api/certificates/{thumbprint}/discard", "/api/certificates/@thumbprint/discard", Reason),
        ("POST /api/aliases/translate", "/api/aliases/translate", """{"text":"alias-0123abcd stopped: alias-89abcdef"}"""),
        ("PUT /api/audit-copy", "/api/audit-copy", """{"host":"syslog.plant","port":6514,"trustedCertificates":"-----BEGIN CERTIFICATE-----"}"""),
        ("POST /api/search", "/api/search", """{"ranges":[{"first":"10.9.0.1","last":"10.9.0.4"}],"fields":{"test":{"community":"public"}}}"""),
        ("POST /api/users", "/api/users", $$"""{"name":"Maria","password":"{{Password}}","role":"Operator","grants":["TakeSnapshots"]}"""),
        ("POST /api/users/services", "/api/users/services", """{"name":"Press","role":"Operator"}"""),
        ("POST /api/users/{name}/keys", "/api/users/Robot/keys", """{"label":"line key"}"""),
        ("POST /api/users/{name}/password", "/api/users/Person/password", $$"""{"password":"{{Password}}"}"""),
        ("PUT /api/users/{name}/access", "/api/users/Person/access", """{"role":"Maintainer","grants":["TranslateLogs"]}"""),
        ("POST /api/key-copy/export", "/api/key-copy/export", $$"""{"password":"{{CopyPassword}}","ownPassword":"{{Password}}"}"""),
        ("POST /api/snapshot/export", "/api/snapshot/export", $$"""{"password":"{{CopyPassword}}"}"""),
        ("POST /api/snapshot/import", "/api/snapshot/import", $$"""{"file":"@snapshot","password":"{{CopyPassword}}"}"""),
        ("POST /api/access/language", "/api/access/language", """{"language":"it"}"""),
        ("POST /api/access/motion", "/api/access/motion", """{"still":true}"""),
        ("POST /api/search/knock", "/api/search/knock", """{"protocol":"test","address":"10.9.0.1"}"""),
        ("POST /api/key-passwords/on", "/api/key-passwords/on", $$"""{"password":"{{Password}}"}"""),
        ("POST /api/key-passwords/off", "/api/key-passwords/off", $$"""{"password":"{{Password}}"}"""),
        ("POST /api/stations/{id}/delete", "/api/stations/line1/delete", Reason),
        ("POST /api/first-start/restore", "/api/first-start/restore", """{"keyCopy":"AAECAw==","keyCopyPassword":"a copy's password","snapshot":"AAECAw==","snapshotPassword":"a snapshot's password"}"""),
        ("POST /api/access/setup", "/api/access/setup", $$"""{"name":"Second","password":"{{Password}}","code":"123456","language":"en"}"""),
        ("POST /api/access/recover", "/api/access/recover", $$"""{"name":"{{StudioHost.AdminName}}","password":"{{Password}}"}"""),
        ("POST /api/access/sign-in", "/api/access/sign-in", $$"""{"name":"Person","password":"{{Password}}"}"""),
        ("POST /api/access/password", "/api/access/password", $$"""{"current":"{{Password}}","password":"{{Password}}"}"""),
    ];

    // Every route that reads a JSON body has a seed here, and every seed a
    // route: a route added without one would never be tried. The MCP
    // server's body is the SDK's to read; its tools' arguments are tried in
    // McpArgumentFuzzTest.
    [Fact]
    public void EveryRouteWithABody_HasASeed()
    {
        string[] withBody =
        [
            .. Host.Service<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(endpoint => endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("application/json") == true)
                .SelectMany(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods
                    .Select(method => $"{method} {(endpoint.RoutePattern.RawText ?? "").TrimEnd('/')}")),
        ];

        Assert.Equal(withBody.Where(route => route != "POST /mcp").Order(StringComparer.Ordinal), Seeds.Select(seed => seed.Route).Order(StringComparer.Ordinal));
    }

    // Whatever JSON a route's body holds, edited from what the page sends,
    // the studio answers with a status below 500, or with a refusal naming
    // the fault of its own it met (the audit log that will not write), and
    // never with an exception nobody answered: the request is the caller's to
    // fix, and a bare 500 would tell them nothing about what, while the logs
    // filled with errors that are not the studio's. Signed in with every
    // role, the dictionary of the aliases open, so each request goes past the
    // checks of who may call it and what is there to call, an owner's
    // recovery on the local channel, the only place it answers; each route is
    // tried in turn, with the state the routes before it left.
    [Fact]
    public async Task AnyBody_IsAnsweredOrRefusedWithAReason()
    {
        Host.Service<LogAliases>().Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal));
        await StudioHost.PostAsync(Admin, "/api/users/services", new { name = "Robot", role = "Operator" });
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "Person", password = Password, role = "Operator" });
        string thumbprint = Host.Certificates.Park("press");
        HttpResponseMessage snapshot = await StudioHost.PostAsync(Admin, "/api/snapshot/export", new { password = CopyPassword });
        string file = Convert.ToBase64String(await snapshot.Content.ReadAsByteArrayAsync(Ct));
        HttpClient client = await Host.SignedInAsync("Everything", Password, Role.Owner);
        List<string> failures = [];

        foreach ((string route, string at, string body) in Seeds)
        {
            var method = new HttpMethod(route[..route.IndexOf(' ', StringComparison.Ordinal)]);
            string path = at.Replace("@thumbprint", thumbprint, StringComparison.Ordinal);
            HttpClient caller = path == "/api/access/recover" ? Host.NewChannelClient() : client;
            if (await BodyFuzz.FailureAsync(caller, method, path, body.Replace("@snapshot", file, StringComparison.Ordinal), Ct) is { } failure)
            {
                failures.Add(failure);
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
