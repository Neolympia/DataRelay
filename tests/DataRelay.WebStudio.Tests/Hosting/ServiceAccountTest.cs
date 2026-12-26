using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Hosting;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A system calling the API with a key, against the product as it runs.
public sealed class ServiceAccountTest : AdminSessionTest
{
    private const string Integrator = "Integrator";

    // A valid service key opens the state of the plant. A key that opened
    // nothing would be useless to the systems it is made for.
    [Fact]
    public async Task Key_ReadsTheState()
    {
        HttpClient system = Host.WithKey(await StudioHost.NewServiceKeyAsync(Admin, "Mes"));

        Assert.Equal(HttpStatusCode.OK, (await system.GetAsync("/api/state", Ct)).StatusCode);
    }

    // A service account made with no role is an observer: it reads the state
    // and the configuration and changes nothing. A service given more than
    // was asked would hold a key that changes the plant.
    [Fact]
    public async Task Key_OfAServiceMadeWithNoRole_ReadsButChangesNothing()
    {
        HttpClient system = Host.WithKey(await StudioHost.NewServiceKeyAsync(Admin, "Mes"));
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/stations/line1")
        {
            Content = new StringContent(StationConfigJson.Serialize(TestStation.Config()), System.Text.Encoding.UTF8, "application/json")
        };

        Assert.Equal(HttpStatusCode.OK, (await system.GetAsync("/api/stations", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await system.SendAsync(save, Ct)).StatusCode);
    }

    // A key is looked up on every call, so a revoked one stops working on the
    // very next request, with no session to wait out.
    [Fact]
    public async Task RevokedKey_StopsWorkingAtOnce()
    {
        JsonElement created = await StudioHost.NewServiceKeyAsync(Admin, "Mes");
        HttpClient system = Host.WithKey(created);

        using var revoke = new HttpRequestMessage(HttpMethod.Delete, $"/api/users/Mes/keys/{created.GetProperty("id").GetString()}");
        await Admin.SendAsync(revoke, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await system.GetAsync("/api/state", Ct)).StatusCode);
    }

    // A key that was never issued is refused as unauthorized. Otherwise a
    // guessed or invented key would open the API.
    [Fact]
    public async Task MadeUpKey_IsRefused()
    {
        using var system = Host.NewClient();
        system.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "drk_000000000000_nothing");

        Assert.Equal(HttpStatusCode.Unauthorized, (await system.GetAsync("/api/state", Ct)).StatusCode);
    }

    // Signing out with a key closes nothing, so it leaves no entry: the log
    // is kept for good. Risk: a service that may only look filling the disk
    // by asking to sign out over and over.
    [Fact]
    public async Task SigningOutWithAKey_IsNotRecorded()
    {
        using HttpClient service = Host.WithKey(await StudioHost.NewServiceKeyAsync(Admin, "Mes", "Observer"));

        await StudioHost.PostAsync(service, "/api/access/sign-out");

        Assert.Empty(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.SignedOut), Ct));
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync("/api/state", Ct)).StatusCode);
    }

    // A system has keys, not a password, so it can never sign in; and a
    // person signs in, so has no keys.
    [Fact]
    public async Task ServicesHaveKeys_PeopleHavePasswords()
    {
        await StudioHost.PostAsync(Admin, "/api/users/services", new { name = "Mes" });
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "Mario", password = "a long enough secret", role = "Observer" });

        HttpResponseMessage signIn = await StudioHost.PostAsync(Host.NewClient(), "/api/access/sign-in", new { name = "Mes", password = "anything at all" });
        HttpResponseMessage personKey = await StudioHost.PostAsync(Admin, "/api/users/Mario/keys", new { label = "x" });
        HttpResponseMessage servicePassword = await StudioHost.PostAsync(Admin, "/api/users/Mes/password", new { password = "a long enough secret" });

        Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, personKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, servicePassword.StatusCode);
    }

    // A key makes no person's account and sets no person's password, however
    // much its service may manage accounts, and both are refused before
    // anything changes. Risk: whoever holds a key making themselves a second
    // person to sign in as, and approving with it what they saved themselves.
    [Fact]
    public async Task AKey_MakesNoPersonsAccount_AndSetsNoPassword()
    {
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "Mario", password = "a long enough secret", role = "Integrator" });
        HttpClient service = Host.WithKey(await StudioHost.NewServiceKeyAsync(Admin, "Mes", "Administrator"));

        HttpResponseMessage made = await StudioHost.PostAsync(service, "/api/users", new { name = "Second", password = "a long enough secret", role = "Integrator" });
        HttpResponseMessage set = await StudioHost.PostAsync(service, "/api/users/Mario/password", new { password = "another long secret" });

        foreach (HttpResponseMessage refused in new[] { made, set })
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("users.byAPerson", (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }

        Assert.Null(Host.Users.Find("Second"));
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(Host.NewClient(), "/api/access/sign-in", new { name = "Mario", password = "a long enough secret" })).StatusCode);
    }

    // The key is seen once, in the answer that creates it; the list shows
    // only its id, label and date.
    [Fact]
    public async Task Key_IsShownOnlyOnce()
    {
        JsonElement created = await StudioHost.NewServiceKeyAsync(Admin, "Mes");
        string list = await Admin.GetStringAsync("/api/users", Ct);
        string file = Encoding.UTF8.GetString(AccessSetup.FolderIn(Host.Data, Host.Service<EngineStartup>().Seal).Open(UserStore.FileName).Value!);
        string key = created.GetProperty("key").GetString()!;

        Assert.Contains(created.GetProperty("id").GetString()!, list, StringComparison.Ordinal);
        Assert.DoesNotContain(key, list, StringComparison.Ordinal);
        Assert.DoesNotContain(key, file, StringComparison.Ordinal);
    }

    // A leaked key is told apart from the others by what it did.
    [Fact]
    public async Task AChangeMadeWithAKey_NamesTheKey()
    {
        JsonElement created = await StudioHost.NewServiceKeyAsync(Admin, "Tool", Integrator);
        HttpClient system = Host.WithKey(created);
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/stations/line1")
        {
            Content = new StringContent(StationConfigJson.Serialize(TestStation.Config()), System.Text.Encoding.UTF8, "application/json")
        };

        HttpResponseMessage saved = await system.SendAsync(save, Ct);
        AuditEntry entry = Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.StationSaved), Ct));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(("Tool", AuditActor.Key(created.GetProperty("id").GetString()!)), (entry.Actor.Name, entry.Actor.Via));
    }
}
