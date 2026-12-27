using System.Net;
using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Hosting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// A controller's script for the page, served by the studio as the controller
// gives it.
public sealed class ControllerPageTest : IAsyncLifetime
{
    private const string Script = "export default { lastMember: () => null, import: null };";

    private static readonly TestController WithPage = new("Paged") { Page = Script };

    private static readonly TestController WithoutPage = new("Plain");

    private StudioHost? _host;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        _host = await StudioHost.StartAsync(catalog: new PieceCatalog(
            [WithPage, WithoutPage],
            TestCatalog.Instance.Protocols,
            [new TestBridge(TestCatalog.Section, WithPage.Name), new TestBridge(TestCatalog.Section, WithoutPage.Name)],
            TestCatalog.Instance.Providers));

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // Rule: the catalog says which controller has a script for the page, and
    // the studio serves that script as the controller gives it, as
    // JavaScript, to every account signed in, an auditor's too, and to nobody
    // else, without the studio's header, since the page loads it with
    // import(), which cannot add one; a controller without one, or one not in
    // the catalog, has none found. Risk: a page offering a controller's import
    // that cannot load, a script the browser refuses for its type, or a page
    // that cannot name a tag's last member for an account that may only read.
    [Fact]
    public async Task AControllersPage_IsServedAsItGivesIt_ToWhoeverReadsTheCatalog()
    {
        HttpClient auditor = await Host.SignedInAsync("Auditor", "a long enough secret", Role.Auditor);
        JsonElement catalog = await auditor.GetFromJsonAsync<JsonElement>("/api/catalog", Ct);
        HttpResponseMessage served = await Host.ForeignPageOf(auditor).GetAsync("/api/catalog/controllers/Paged/page.js", Ct);

        Assert.Equal(
            [("Paged", true), ("Plain", false)],
            catalog.GetProperty("controllers").EnumerateArray().Select(controller => (controller.GetProperty("name").GetString(), controller.GetProperty("page").GetBoolean())));
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("text/javascript", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Script, await served.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync("/api/catalog/controllers/Plain/page.js", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync("/api/catalog/controllers/Nobody/page.js", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.NewClient().GetAsync("/api/catalog/controllers/Paged/page.js", Ct)).StatusCode);
    }

    // The script, which any page of this computer's name may load with the
    // cookie alone, does not lengthen the session: tried past half of the idle
    // time, when a request the person makes renews the cookie. Risk: a page of
    // another port that keeps a forgotten session from ever ending.
    [Fact]
    public async Task AControllersPage_DoesNotLengthenTheSession()
    {
        var clock = new ManualClock();
        Host.Service<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme).TimeProvider = clock;
        await Host.AdminAsync();
        SessionCopy session = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);
        clock.Advance(TimeSpan.FromMinutes(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/catalog/controllers/Paged/page.js");
        session.SendWith(request);

        HttpResponseMessage served = await Host.NewCookielessClient().SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.False(served.Headers.Contains("Set-Cookie"));
    }
}
