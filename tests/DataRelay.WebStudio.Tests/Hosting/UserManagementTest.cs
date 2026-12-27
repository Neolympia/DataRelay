using System.Net;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Managing accounts over HTTP, against the product as it runs.
public sealed class UserManagementTest : AdminSessionTest
{
    // An account is created over HTTP and appears in the list with its name
    // and role, never with its password hash or session stamp. The list is
    // read by every administrator and must not hand out what is needed to
    // guess passwords.
    [Fact]
    public async Task Create_ThenList_ShowsNoHashes()
    {
        HttpResponseMessage created = await StudioHost.PostAsync(Admin, "/api/users", new { name = "Mario", password = "a long enough secret", role = "Operator" });
        string list = await Admin.GetStringAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Contains("\"Mario\"", list, StringComparison.Ordinal);
        Assert.Contains("\"Operator\"", list, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", list, StringComparison.Ordinal);
        Assert.DoesNotContain("stamp", list, StringComparison.OrdinalIgnoreCase);
    }

    // Managing accounts is the administrator's; an integrator changes the
    // plant but not who may change it.
    [Fact]
    public async Task Integrator_CannotManageAccounts()
    {
        HttpClient integrator = await Host.SignedInAsync("Builder", "a long enough secret", Role.Integrator);

        Assert.Equal(HttpStatusCode.Forbidden, (await integrator.GetAsync("/api/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(integrator, "/api/users", new { name = "X", password = "a long enough secret", role = "Observer" })).StatusCode);
    }

    // An account needs a role, whichever way the body leaves it out: a new
    // person with no role key and a change of access with an empty body are
    // both refused as a bad request under users.roleRequired, never an error
    // of the service. Risk: a body a client forgot a field of would answer a
    // 500 the page cannot explain, or make an account nobody can use. Tried
    // with POST /api/users without a role, and PUT .../access with {}.
    [Fact]
    public async Task AnAccountBodyWithoutARole_IsRefusedAsRoleRequired()
    {
        HttpResponseMessage created = await StudioHost.PostAsync(Admin, "/api/users", new { name = "Mario", password = "a long enough secret" });
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "Luigi", password = "a long enough secret", role = "Operator" });
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/users/Luigi/access") { Content = JsonContent.Create(new { }) };
        HttpResponseMessage changed = await Admin.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Equal("users.roleRequired", (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal("users.roleRequired", (await changed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Null(Host.Users.Find("Mario"));
        Assert.Equal(Role.Operator, Host.Users.Find("Luigi")!.Role);
    }

    // The account list, for the page and for the MCP tool alike, is in
    // ascending order of name with capitals ignored. Risk: a list that comes
    // in the order of the file or reversed moves the accounts about on the
    // page at each change. Tried with zeta, Alpha and mario added after the
    // first account Admin.
    [Fact]
    public async Task TheAccountList_IsInAscendingOrderOfNameIgnoringCase()
    {
        foreach (string name in (string[])["zeta", "Alpha", "mario"])
        {
            await StudioHost.PostAsync(Admin, "/api/users", new { name, password = "a long enough secret", role = "Operator" });
        }

        JsonElement list = await Admin.GetFromJsonAsync<JsonElement>("/api/users", Ct);

        Assert.Equal(["Admin", "Alpha", "mario", "zeta"], list.EnumerateArray().Select(each => each.GetProperty("name").GetString()));
    }

    // A person shows no keys at all (null) and a service shows the array of
    // its keys, by id and label, whether it has any or not. Risk: the page
    // takes a person for a service with keys, or a service with no key yet
    // for a person. Tried with a person, a service with no key and a service
    // with one.
    [Fact]
    public async Task OnlyAServiceShowsKeys_APersonShowsNull()
    {
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "Mario", password = "a long enough secret", role = "Operator" });
        await StudioHost.PostAsync(Admin, "/api/users/services", new { name = "bare" });
        await StudioHost.NewServiceKeyAsync(Admin, "keyed");

        JsonElement list = await Admin.GetFromJsonAsync<JsonElement>("/api/users", Ct);
        Dictionary<string, JsonElement> keys = list.EnumerateArray().ToDictionary(each => each.GetProperty("name").GetString()!, each => each.GetProperty("keys"));

        Assert.Equal(JsonValueKind.Null, keys["Mario"].ValueKind);
        Assert.Equal(JsonValueKind.Array, keys["bare"].ValueKind);
        Assert.Empty(keys["bare"].EnumerateArray());
        Assert.Equal("test key", Assert.Single(keys["keyed"].EnumerateArray()).GetProperty("label").GetString());
    }

    // The list says of each account whether whoever reads it may change it,
    // by the rule the changes obey: an administrator manages those below
    // them, never an owner nor themselves. Risk: a page that offers a change
    // the server refuses, or hides one it allows. Tried with an administrator
    // reading an observer, the first account (an owner) and themselves.
    [Fact]
    public async Task TheList_SaysWhichAccountsTheReaderManages()
    {
        await StudioHost.PostAsync(Admin, "/api/users", new { name = "ada", password = "a long enough secret", role = "Observer" });
        HttpClient boss = await Host.SignedInAsync("boss", "a long enough secret", Role.Administrator);

        JsonElement list = await boss.GetFromJsonAsync<JsonElement>("/api/users", Ct);
        Dictionary<string, bool> managed = list.EnumerateArray().ToDictionary(each => each.GetProperty("name").GetString()!, each => each.GetProperty("managed").GetBoolean());

        Assert.Equal(new Dictionary<string, bool> { ["ada"] = true, [StudioHost.AdminName] = false, ["boss"] = false }, managed);
    }

    // What the page is offered to give - each role with the grants that add
    // to it, and whether a service may hold it - is exactly what the server
    // accepts: every role offered, with all its grants, makes a person, and a
    // service where the offer says so and only there. Whoever manages no
    // account is offered nothing. Risk: a choice on the page the server
    // refuses, or a power the page never offers. Tried with the owner's
    // offer, an administrator's and an observer's.
    [Fact]
    public async Task TheOffer_IsWhatTheServerAccepts()
    {
        HttpClient boss = await Host.SignedInAsync("boss", "a long enough secret", Role.Administrator);
        HttpClient watcher = await Host.SignedInAsync("watcher", "a long enough secret", Role.Observer);

        JsonElement offer = await OfferAsync(Admin);
        List<string> refused = [];
        foreach (JsonElement offered in offer.EnumerateArray())
        {
            string role = offered.GetProperty("role").GetString()!;
            string[] grants = [.. offered.GetProperty("grants").EnumerateArray().Select(grant => grant.GetString()!)];
            HttpResponseMessage person = await StudioHost.PostAsync(Admin, "/api/users", new { name = $"p-{role}", password = "a long enough secret", role, grants });
            HttpResponseMessage service = await StudioHost.PostAsync(Admin, "/api/users/services", new { name = $"s-{role}", role, grants });
            if (person.StatusCode != HttpStatusCode.OK || (service.StatusCode == HttpStatusCode.OK) != offered.GetProperty("service").GetBoolean())
            {
                refused.Add(role);
            }
        }

        Assert.Empty(refused);
        Assert.Equal(Enum.GetNames<Role>(), Roles(offer));
        Assert.Equal(["Observer", "Operator", "Maintainer", "Integrator"], Roles(await OfferAsync(boss)));
        Assert.Equal(["TakeSnapshots", "ManageCertificates", "TranslateLogs", "ApproveStations"], offer[1].GetProperty("grants").EnumerateArray().Select(grant => grant.GetString()));
        Assert.Equal(["TranslateLogs", "ApproveStations"], offer[2].GetProperty("grants").EnumerateArray().Select(grant => grant.GetString()));
        Assert.Empty((await OfferAsync(watcher)).EnumerateArray());
    }

    private static async Task<JsonElement> OfferAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/access", Ct)).GetProperty("user").GetProperty("offer");

    private static IEnumerable<string?> Roles(JsonElement offer) => offer.EnumerateArray().Select(each => each.GetProperty("role").GetString());

    // An account removed ends its sessions at once: the cookie of a person the
    // administrator deleted is answered 401 on the next request, not an error
    // of the service. Risk: a deleted account's page, still open, gets a 500
    // at every request instead of the sign-in page.
    [Fact]
    public async Task ARemovedAccountsSession_IsAnswered401()
    {
        HttpClient mario = await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);
        Assert.Equal(HttpStatusCode.OK, (await mario.GetAsync("/api/state", Ct)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/users/Mario");
        Assert.Equal(HttpStatusCode.OK, (await Admin.SendAsync(request, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await mario.GetAsync("/api/state", Ct)).StatusCode);
    }

    // Taking a role away works on the next request, not when the session
    // happens to expire.
    [Fact]
    public async Task RolesChanged_EndTheSessionsOfThatAccount()
    {
        HttpClient mario = await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);
        Assert.Equal(HttpStatusCode.OK, (await mario.GetAsync("/api/state", Ct)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/users/Mario/access") { Content = JsonContent.Create(new { role = "Operator" }) };
        HttpResponseMessage changed = await Admin.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mario.GetAsync("/api/state", Ct)).StatusCode);
    }

    // Setting somebody else's password ends the sessions they had and the old
    // password with them: whoever held it before, rightly or not, is out.
    [Fact]
    public async Task PasswordReset_EndsTheirSessionAndTheOldPassword()
    {
        HttpClient mario = await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);

        HttpResponseMessage reset = await StudioHost.PostAsync(Admin, "/api/users/Mario/password", new { password = "a brand new secret" });

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mario.GetAsync("/api/state", Ct)).StatusCode);
        Assert.Null(Host.Users.SignIn("Mario", "a long enough secret"));
    }

    // An account outside the reach of whoever changes it - their own, a
    // peer's, a higher role's - is refused as forbidden with its own code, so
    // the page and the terminal say why. Tried with the first account, an
    // owner, removing itself: without an owner left, nobody could ever fix
    // the accounts again.
    [Fact]
    public async Task AnAccountOutOfReach_IsRefusedWithAReason()
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/users/{StudioHost.AdminName}");

        HttpResponseMessage response = await Admin.SendAsync(request, Ct);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("users.notManaged", refusal.GetProperty("code").GetString());
        Assert.NotNull(Host.Users.Find(StudioHost.AdminName));
    }

    // A session left open on a shared panel is not enough to take the
    // account: the current password is asked for.
    [Fact]
    public async Task OwnPassword_NeedsTheCurrentOneAndKeepsYouSignedIn()
    {
        HttpClient mario = await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);

        HttpResponseMessage wrong = await StudioHost.PostAsync(mario, "/api/access/password", new { current = "not my password", password = "a brand new secret" });
        HttpResponseMessage right = await StudioHost.PostAsync(mario, "/api/access/password", new { current = "a long enough secret", password = "a brand new secret" });

        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await mario.GetAsync("/api/state", Ct)).StatusCode);
        Assert.NotNull(Host.Users.SignIn("Mario", "a brand new secret"));
    }

    // While an account's own password is being changed, another change of it is
    // refused at once and the first goes on; once it is over, a new one is
    // taken. Each change holds the turn of the data key's slots, which every
    // administrator's sign-in waits for: queued, one person's requests would
    // keep the administrators out for as long as they went on. The first is
    // held where it waits to check the current password, every check allowed
    // for the name from where it signed in being taken: those from elsewhere
    // do not hold it back.
    [Fact]
    public async Task OwnPassword_IsChangedOnceAtATime()
    {
        HttpClient mario = await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);
        SignInThrottle throttle = Host.Service<SignInThrottle>();
        const string Here = "loopback as Mario";
        for (int check = 0; check < SignInThrottle.AllowedForNameFromAddress; check++)
        {
            Assert.Null(await throttle.EnterAsync(Here, "Mario", Ct));
        }

        Task<HttpResponseMessage>[] both =
        [
            StudioHost.PostAsync(mario, "/api/access/password", new { current = "a long enough secret", password = "a brand new secret" }),
            StudioHost.PostAsync(mario, "/api/access/password", new { current = "a long enough secret", password = "a brand new secret" }),
        ];
        HttpResponseMessage refused = await (await Task.WhenAny(both)).WaitAsync(TimeSpan.FromSeconds(20), Ct);
        bool firstWaits = both.Count(change => change.IsCompleted) == 1;
        for (int check = 0; check < SignInThrottle.AllowedForNameFromAddress; check++)
        {
            throttle.Leave(Here, "Mario");
        }

        HttpResponseMessage[] answers = await Task.WhenAll(both);
        Assert.True(firstWaits);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("access.passwordChangeBusy", (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, answers.Single(answer => answer != refused).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(mario, "/api/access/password", new { current = "a brand new secret", password = "another new secret" })).StatusCode);
    }
}
