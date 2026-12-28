using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Signing in and what a session allows, against the product as it runs.
public sealed class AccessFlowTest : IAsyncLifetime
{
    private StudioHost? _host;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await StudioHost.StartAsync();

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // The page has to load to ask for a name; nothing behind it does
    // without a session.
    [Theory]
    [InlineData("/api/state")]
    [InlineData("/api/stations")]
    [InlineData("/api/configuration")]
    public async Task WithoutASession_TheApiAnswers401(string path)
    {
        HttpResponseMessage response = await Host.NewClient().GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A body past SmallBody.MaxBytes is refused before it is read, on every
    // route that takes only a name, an address or a reason: a new station,
    // what is done to one, a string's length asked of a PLC, a certificate's
    // trust, a search. Several of them write what they are given in the
    // audit log, where the framework's own limit would let 30 MB in at a time.
    [Theory]
    [InlineData("/api/stations")]
    [InlineData("/api/stations/line1/delete")]
    [InlineData("/api/stations/line1/apply")]
    [InlineData("/api/stations/line1/approve")]
    [InlineData("/api/stations/line1/versions/1/apply")]
    [InlineData("/api/online/line1/take-offline")]
    [InlineData("/api/plcs/line1/length")]
    [InlineData("/api/certificates/ABCD/trust")]
    [InlineData("/api/search")]
    [InlineData("/api/search/knock")]
    public async Task ASmallBodyPastTheLimit_IsRefusedBeforeItIsRead(string path)
    {
        HttpClient admin = await Host.AdminAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(admin, path, new { reason = new string('A', SmallBody.MaxBytes) });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    // What a caller may do is asked again once the body of their request is
    // in, right before the work: a request held open while the account is
    // demoted, or its session ends, changes nothing. Tried with a station
    // created by an integrator demoted meanwhile (the new stamp ends the
    // session too), and by a key whose service lost the role. Risk: whoever
    // is put out keeps a request open for hours, and acts with the power
    // they no longer have.
    [Fact]
    public async Task ARequestHeldOpen_LosesThePowerItsCallerLost()
    {
        HttpClient admin = await Host.AdminAsync();
        HttpClient ivo = await Host.SignedInAsync("Ivo", "Ivo's long enough secret", Role.Integrator);
        HttpClient robot = Host.WithKey(await StudioHost.NewServiceKeyAsync(admin, "Robot", "Integrator"));
        var by = new AuditActor(StudioHost.AdminName, AuditActor.Session, null);

        HttpResponseMessage session = await HeldWhileAsync(ivo, () => Host.Users.SetAccessAsync("Ivo", Role.Observer, [], by, Ct));
        HttpResponseMessage key = await HeldWhileAsync(robot, () => Host.Users.SetAccessAsync("Robot", Role.Observer, [], by, Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, key.StatusCode);
        Assert.Empty(Directory.EnumerateFiles(Host.Stations));
    }

    private static async Task<HttpResponseMessage> HeldWhileAsync(HttpClient client, Func<Task> meanwhile)
    {
        using var body = new HeldBody("""{"name":"Held","endpoint":"test://10.0.0.1","controller":"Test"}""");
        async Task<HttpResponseMessage> SendAsync() => await client.PostAsync("/api/stations", body, Ct);
        Task<HttpResponseMessage> answer = SendAsync();
        await body.Begun;

        // Once the route has let the caller in and waits for the body; before
        // that the demotion would be found by the ordinary check.
        await Task.Delay(500, Ct);
        await meanwhile();
        body.Release();
        return await answer;
    }

    // A body past AccessEndpoints.MaxBodyBytes is refused before it is read,
    // on every route that takes a password: the first account, signing in,
    // one's own password, an account made or its password set. Signing in is
    // open to anyone who reaches the studio, and a password of any length
    // would be read whole and hashed.
    [Theory]
    [InlineData("/api/access/setup")]
    [InlineData("/api/access/sign-in")]
    [InlineData("/api/access/password")]
    [InlineData("/api/users")]
    [InlineData("/api/users/Admin/password")]
    public async Task APasswordBodyPastTheLimit_IsRefusedBeforeItIsRead(string path)
    {
        HttpClient admin = await Host.AdminAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(admin, path, new { name = "Admin", password = new string('A', AccessEndpoints.MaxBodyBytes) });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    // The live channel needs a session like the rest of the API; without one
    // it is refused at the start of the connection. Otherwise anyone who can
    // reach the studio could watch the plant.
    [Fact]
    public async Task WithoutASession_TheLiveChannelIsClosed()
    {
        HttpResponseMessage response = await Host.NewClient().PostAsync("/hub/live/negotiate?negotiateVersion=1", null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A new installation says that setup is required; creating the first
    // account signs it in at once with the capabilities of its roles, and
    // setup is no longer required. If it did not, the first person would be
    // stuck at the sign-in page.
    [Fact]
    public async Task FreshInstallation_AsksForTheFirstAccount_ThenSignsItIn()
    {
        HttpClient client = Host.NewClient();
        Assert.True((await AccessAsync(client)).GetProperty("setupRequired").GetBoolean());

        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });
        JsonElement access = await AccessAsync(client);

        Assert.True(response.IsSuccessStatusCode);
        Assert.False(access.GetProperty("setupRequired").GetBoolean());
        Assert.Equal("Admin", access.GetProperty("user").GetProperty("name").GetString());
        string[] capabilities = [.. access.GetProperty("user").GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()!)];
        Assert.Contains(nameof(Capability.ManageUsers), capabilities);
        Assert.Contains(nameof(Capability.ApplyConfiguration), capabilities);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/state", Ct)).StatusCode);
    }

    // The place the first account is made from is one its owner signed in
    // from: with the name's own count full of wrong passwords typed elsewhere,
    // they still get in there. Risk: whoever reaches the page keeping out,
    // for as long as they like, the only account that can add others.
    [Fact]
    public async Task TheFirstAccountsOwnPlace_IsNotShutByGuessesFromElsewhere()
    {
        await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });
        for (int machine = 1; machine <= SignInThrottle.AllowedForName; machine++)
        {
            Host.Service<SignInThrottle>().Failed($"10.1.0.{machine}", "Admin");
        }

        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/sign-in", new { name = "Admin", password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // On a new installation, a request that reaches this computer under
    // another name, with the studio's own header, makes no account and is
    // refused, although it comes over loopback. It is what a page of another
    // site can send from a browser here once it points its own name at
    // 127.0.0.1: accepted, that site would be the owner of DataRelay, inside
    // the plant's network.
    [Fact]
    public async Task FirstAccount_AskedUnderAnotherName_IsRefused()
    {
        HttpClient client = Host.NewClient();
        client.DefaultRequestHeaders.Host = "plant.example";

        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/access/setup", new { name = "Intruder", password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(Host.Users.Find("Intruder"));
    }

    // DataRelay's version is told to who is signed in and to nobody else:
    // whoever only reaches the studio would learn from it which known
    // vulnerabilities to try.
    [Fact]
    public async Task TheVersion_IsToldOnlyToWhoIsSignedIn()
    {
        HttpClient admin = await Host.AdminAsync();

        string outside = await Host.NewClient().GetStringAsync("/api/access", Ct);
        JsonElement inside = await AccessAsync(admin);

        Assert.DoesNotContain(DataRelayVersion.Text, outside, StringComparison.Ordinal);
        Assert.Equal(DataRelayVersion.Text, inside.GetProperty("user").GetProperty("version").GetString());
    }

    // Once an account exists the setup route is closed to everybody: it
    // answers a conflict and creates nothing. Otherwise anyone could add an
    // account of their own to a running studio.
    [Fact]
    public async Task SecondSetup_IsRefused()
    {
        await Host.AdminAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Intruder", password = "another long secret" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Null(Host.Users.Find("Intruder"));
    }

    // While another request holds the setup gate (a first account or a restore
    // under way), the setup route answers 409 access.setupBusy and creates
    // nothing; once the gate is given back it goes through. Risk: a second
    // first account made while the key it is sealed under may be replaced, or
    // a busy gate told to the person as if the account already existed.
    [Fact]
    public async Task Setup_WhileTheGateIsTaken_AnswersBusyThenGoesThroughWhenFree()
    {
        HttpResponseMessage busy;
        using (Host.Service<SetupGate>().TryTake())
        {
            busy = await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });
        }

        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Equal("access.setupBusy", (await busy.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.True(Host.Users.IsEmpty);
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword })).StatusCode);
    }

    // Two first accounts asked for at once create one account: the other is
    // refused, by the setup gate while the first is under way. Only one may
    // ever be the most powerful account created without signing in.
    [Fact]
    public async Task TwoSetupsAtOnce_CreateOneAccountOnly()
    {
        Task<HttpResponseMessage>[] setups =
        [
            StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword }),
            StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Other", password = StudioHost.AdminPassword }),
        ];

        HttpResponseMessage[] responses = await Task.WhenAll(setups);

        Assert.Single(Host.Users.All);
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
    }

    // The first account is held to the password minimum too: a short password
    // is a bad request and no account exists afterwards. Otherwise the most
    // powerful account could be the easiest to guess.
    [Fact]
    public async Task Setup_WithAShortPassword_IsRefused()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(Host.Users.IsEmpty);
    }

    // The same answer whichever of the two was wrong, so nobody learns which
    // names exist.
    [Fact]
    public async Task SignIn_WrongNameOrPassword_SaySoTheSameWay()
    {
        await Host.AdminAsync();

        HttpResponseMessage wrongPassword = await StudioHost.PostAsync(Host.NewClient(), "/api/access/sign-in", new { name = "Admin", password = "not the password" });
        HttpResponseMessage wrongName = await StudioHost.PostAsync(Host.NewClient(), "/api/access/sign-in", new { name = "Nobody", password = "not the password" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(Ct), await wrongName.Content.ReadAsStringAsync(Ct));
        Assert.Contains("access.wrongCredentials", await wrongName.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // The page translates refusals by their code; the English message is for
    // logs and for whoever calls the API directly.
    [Fact]
    public async Task Refusal_CarriesACodeTheValuesAndTheEnglishMessage()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = "short" });
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal("access.passwordTooShort", refusal.GetProperty("code").GetString());
        Assert.Equal(12, refusal.GetProperty("values").GetProperty("min").GetInt32());
        Assert.Contains("12 characters", refusal.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    // The language the page showed while the first account was created
    // becomes that account's own, and follows it to any browser.
    [Fact]
    public async Task Setup_KeepsThePagesLanguageForTheAccount()
    {
        HttpClient client = Host.NewClient();

        await StudioHost.PostAsync(client, "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword, language = "ja" });

        Assert.Equal("ja", (await AccessAsync(client)).GetProperty("user").GetProperty("language").GetString());
    }

    // A signed-in person can change their language to one the page supports
    // and it is kept on the account; any other language is a bad request.
    // Otherwise the choice would be lost or an unknown value stored.
    [Fact]
    public async Task Language_ChangedByTheUser_IsKept()
    {
        HttpClient admin = await Host.AdminAsync();

        HttpResponseMessage changed = await StudioHost.PostAsync(admin, "/api/access/language", new { language = "de" });
        HttpResponseMessage unknown = await StudioHost.PostAsync(admin, "/api/access/language", new { language = "fr" });

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal("de", Host.Users.Find(StudioHost.AdminName)!.Language);
    }

    // A signed-in person chooses whether their page keeps still, and the
    // choice is kept on the account and told back with who is signed in; a
    // body that does not say which is a bad request. Otherwise the page would
    // move or keep still by the computer it is opened on, or a malformed
    // request would silently turn the motion back on.
    [Fact]
    public async Task Motion_ChosenByTheUser_IsKeptAndToldBack()
    {
        HttpClient admin = await Host.AdminAsync();
        bool before = (await AccessAsync(admin)).GetProperty("user").GetProperty("still").GetBoolean();

        HttpResponseMessage still = await StudioHost.PostAsync(admin, "/api/access/motion", new { still = true });
        HttpResponseMessage unsaid = await StudioHost.PostAsync(admin, "/api/access/motion", new { });

        Assert.False(before);
        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unsaid.StatusCode);
        Assert.True(Host.Users.Find(StudioHost.AdminName)!.Still);
        Assert.True((await AccessAsync(admin)).GetProperty("user").GetProperty("still").GetBoolean());
    }

    // Choosing how the page moves needs a session. Otherwise anyone could
    // change the choice kept on any account.
    [Fact]
    public async Task Motion_WithoutASession_IsRefused()
    {
        await Host.AdminAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/motion", new { still = true });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Changing the language needs a session. Otherwise anyone could change
    // the stored language of any account.
    [Fact]
    public async Task Language_WithoutASession_IsRefused()
    {
        await Host.AdminAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/language", new { language = "de" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // The attempt that uses up the last chance already says so, and from
    // then on even the right password waits: a guesser learns nothing from
    // the attempts after the lock. The wait goes out in seconds in the body
    // and in Retry-After alike, so a client other than the page also knows
    // when to come back instead of hammering the lock.
    [Fact]
    public async Task SignIn_TooManyWrongPasswords_LocksEvenTheRightOne()
    {
        await Host.AdminAsync();
        HttpClient client = Host.NewClient();
        HttpResponseMessage last = null!;
        for (int attempt = 0; attempt < SignInThrottle.AllowedForNameFromAddress; attempt++)
        {
            last = await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = "Admin", password = "a wrong guess" });
        }

        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = "Admin", password = StudioHost.AdminPassword });
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("access.lockedOut", refusal.GetProperty("code").GetString());
        Assert.Equal(60, refusal.GetProperty("values").GetProperty("seconds").GetInt32());
        Assert.Equal(TimeSpan.FromSeconds(refusal.GetProperty("values").GetProperty("seconds").GetInt32()), response.Headers.RetryAfter?.Delta);
    }

    // A name nobody has locks the same way, so the lock gives no names away.
    [Fact]
    public async Task SignIn_UnknownName_LocksTheSameWay()
    {
        HttpClient client = Host.NewClient();
        for (int attempt = 0; attempt < SignInThrottle.AllowedForNameFromAddress; attempt++)
        {
            await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = "Ghost", password = "a wrong guess" });
        }

        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = "Ghost", password = "a wrong guess" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    // Whoever has no account can still type any name, and what the locks count
    // is kept: a name longer than any account can have is cut first, so names
    // that differ only past there are one, and lock together. Risk: somebody
    // filling the disk with names as long as a request.
    [Fact]
    public async Task NamesLongerThanAnyAccounts_AreCountedCut()
    {
        string name = new('x', AccessEndpoints.MaxBodyBytes / 2);
        HttpClient client = Host.NewClient();
        for (int attempt = 0; attempt < SignInThrottle.AllowedForNameFromAddress; attempt++)
        {
            await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = name + attempt, password = "a wrong guess" });
        }

        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/access/sign-in", new { name, password = "a wrong guess" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    // A wrong password for a name no account has is recorded, and so is the
    // lock it brings on, with where it came from but not with what was typed;
    // for an account's, with the account's name as it is kept. Risk: somebody
    // who types their password in the name's field leaves it in clear in a log
    // the auditors read, copied to another machine and never deleted.
    [Fact]
    public async Task ANameNoAccountHas_IsNotWrittenInTheLog()
    {
        const string Typed = "my own secret password";
        await Host.AdminAsync();
        HttpClient client = Host.NewClient();
        await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = StudioHost.AdminName.ToUpperInvariant(), password = "a wrong guess" });
        for (int attempt = 0; attempt < SignInThrottle.AllowedForNameFromAddress; attempt++)
        {
            await StudioHost.PostAsync(client, "/api/access/sign-in", new { name = Typed, password = "a wrong guess" });
        }

        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(), Ct);

        Assert.DoesNotContain(Typed, JsonSerializer.Serialize(entries), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(StudioHost.AdminName, Assert.Single(entries, entry => entry is { Action: AuditAction.WrongPassword, Target: not null }).Target);
        AuditEntry[] unknown = [.. entries.Where(entry => entry.Action is AuditAction.WrongPassword or AuditAction.LockedOut && entry.Target is null)];
        Assert.Equal(SignInThrottle.AllowedForNameFromAddress + 1, unknown.Length);
        Assert.All(unknown, entry => Assert.Equal("127.0.0.1", entry.Actor.Address));
    }

    // Signing out answers by telling the browser to delete the session
    // cookie: the Set-Cookie of the answer names the session cookie with no
    // value and a date in the past. The session is also listed as closed on
    // the server, but a cookie left in the browser would keep sending a copy
    // of a session that is over, to whoever uses the computer next.
    [Fact]
    public async Task SigningOut_TellsTheBrowserToDeleteItsSessionCookie()
    {
        HttpClient admin = await Host.AdminAsync();

        HttpResponseMessage signedOut = await StudioHost.PostAsync(admin, "/api/access/sign-out");

        string deleted = Assert.Single(signedOut.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("DataRelay.Session", StringComparison.Ordinal));
        Assert.StartsWith("DataRelay.Session=;", deleted, StringComparison.Ordinal);
        Assert.Contains("expires=Thu, 01 Jan 1970", deleted, StringComparison.OrdinalIgnoreCase);
    }

    // Who signed in and out, and every wrong password with the lock it brings
    // on, is in the audit log with how they proved it and from where;
    // attempts made while locked are neither checked nor recorded.
    [Fact]
    public async Task SigningInAndOut_AndEveryWrongPassword_AreRecorded()
    {
        HttpClient admin = await Host.AdminAsync();
        await Host.SignedInAsync("Mario", "a long enough secret", Role.Observer);
        await StudioHost.PostAsync(admin, "/api/access/sign-out");
        HttpClient guesser = Host.NewClient();
        for (int attempt = 0; attempt <= SignInThrottle.AllowedForNameFromAddress; attempt++)
        {
            await StudioHost.PostAsync(guesser, "/api/access/sign-in", new { name = "Admin", password = "a wrong guess" });
        }

        IReadOnlyList<AuditEntry> entries = [.. (await Host.Audit.FindAsync(new AuditQuery(), Ct)).Reverse()];

        Assert.Equal(
            [
                AuditAction.AccountCreated, AuditAction.AccountCreated, AuditAction.SignedIn, AuditAction.SignedOut,
                AuditAction.WrongPassword, AuditAction.WrongPassword, AuditAction.WrongPassword, AuditAction.LockedOut
            ],
            entries.Select(entry => entry.Action));
        Assert.Equal(new AuditActor("Admin", AuditActor.Setup, "127.0.0.1"), entries[0].Actor);
        Assert.Equal(new AuditActor("Mario", AuditActor.Password, "127.0.0.1"), entries[2].Actor);
        Assert.Equal(new AuditActor("Admin", AuditActor.Session, "127.0.0.1"), entries[3].Actor);
        Assert.Equal((new AuditActor(null, AuditActor.Nobody, "127.0.0.1"), "Admin"), (entries[4].Actor, entries[4].Target));
        Assert.Equal("60", entries[7].Detail);
    }

    // The session cookie is out of reach of the page's scripts (HttpOnly) and
    // never sent along by another site's pages (SameSite=Strict), so neither
    // injected script nor a hostile page can use it.
    [Fact]
    public async Task SessionCookie_IsHiddenFromScriptsAndStaysOnThisSite()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });

        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    // An observer sees the configuration but can neither edit nor apply it.
    [Fact]
    public async Task Observer_ReadsButCannotChange()
    {
        await Host.AdminAsync();
        HttpClient observer = await Host.SignedInAsync("Watcher", "a long enough secret", Role.Observer);

        HttpResponseMessage list = await observer.GetAsync("/api/stations", Ct);
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/stations/line1")
        {
            Content = new StringContent(StationConfigJson.Serialize(TestStation.Config()), Encoding.UTF8, "application/json")
        };
        HttpResponseMessage saved = await observer.SendAsync(save, Ct);
        HttpResponseMessage applied = await StudioHost.PostAsync(observer, "/api/stations/line1/apply");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, saved.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, applied.StatusCode);
        Assert.False(File.Exists(Path.Combine(Host.Stations, "line1.json")));
    }

    // The auditor reads the record of changes and nothing else.
    [Fact]
    public async Task Auditor_DoesNotSeeThePlant()
    {
        await Host.AdminAsync();
        HttpClient auditor = await Host.SignedInAsync("Checker", "a long enough secret", Role.Auditor);

        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/state", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/stations", Ct)).StatusCode);
    }

    // A session that began in the future is refused, but for the few minutes
    // a clock is put back by while people work. Risk: one opened while the
    // clock ran ahead, or ended by a restore made then, still valid once the
    // clock is set right, for longer than any session lasts.
    [Theory]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public async Task ASessionBegunInTheFuture_IsRefused(int minutes, bool valid)
    {
        await Host.AdminAsync();
        UserAccount admin = Host.Users.Find(StudioHost.AdminName)!;
        string began = (DateTimeOffset.UtcNow + TimeSpan.FromMinutes(minutes)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var session = new ClaimsPrincipal(new ClaimsIdentity(
            [new(ClaimTypes.Name, admin.Name), new("datarelay:stamp", admin.Stamp), new("datarelay:signed-in", began), new("datarelay:session", "one")], "test"));

        Assert.Equal(valid, AccessSetup.StillValid(session, Host.Users, Host.ClosedSessions) is not null);
    }

    // After signing out, the session's cookie no longer opens the API, nor
    // does a copy of it taken before. The cookie carries all it needs, so a
    // sign-out that only deleted it from the browser would leave a copy on a
    // shared machine, or one caught on the way, usable for hours.
    [Fact]
    public async Task SignOut_EndsTheSession_EvenForACopyOfItsCookie()
    {
        HttpClient admin = await Host.AdminAsync();
        SessionCopy copy = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);
        Assert.Equal(HttpStatusCode.OK, (await AsAsync(HttpMethod.Get, "/api/state", copy)).StatusCode);

        await AsAsync(HttpMethod.Post, "/api/access/sign-out", copy);

        Assert.Equal(HttpStatusCode.Unauthorized, (await AsAsync(HttpMethod.Get, "/api/state", copy)).StatusCode);
        await StudioHost.PostAsync(admin, "/api/access/sign-out");
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/state", Ct)).StatusCode);
    }

    // Signing out ends that session only: the same account signed in on
    // another computer stays signed in. Otherwise leaving one workstation
    // would throw the operator out of the one still running the line.
    [Fact]
    public async Task SignOut_LeavesTheAccountsOtherSessionsOpen()
    {
        HttpClient admin = await Host.AdminAsync();
        SessionCopy other = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);

        await AsAsync(HttpMethod.Post, "/api/access/sign-out", other);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/state", Ct)).StatusCode);
    }

    // Up to ClosedSessions.MostPerAccount closed sessions listed for one
    // account, a sign-out closes its own session alone; one more ends every
    // session of the account and drops its entries. Without the limit
    // somebody signing in and out in a loop would grow the file without end.
    [Theory]
    [InlineData(ClosedSessions.MostPerAccount - 1, HttpStatusCode.OK, true)]
    [InlineData(ClosedSessions.MostPerAccount, HttpStatusCode.Unauthorized, false)]
    public async Task SignOut_PastTheLimitOfClosedSessions_EndsEveryOneOfTheAccount(int alreadyClosed, HttpStatusCode otherSession, bool listed)
    {
        HttpClient admin = await Host.AdminAsync();
        SessionCopy leaving = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);
        for (int i = 0; i < alreadyClosed; i++)
        {
            Host.ClosedSessions.Close(StudioHost.AdminName, $"closed-{i}", DateTimeOffset.UtcNow + TimeSpan.FromHours(1));
        }

        await AsAsync(HttpMethod.Post, "/api/access/sign-out", leaving);

        Assert.Equal(otherSession, (await admin.GetAsync("/api/state", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AsAsync(HttpMethod.Get, "/api/state", leaving)).StatusCode);
        for (int i = 0; i < alreadyClosed; i++)
        {
            Assert.Equal(listed, Host.ClosedSessions.IsClosed($"closed-{i}", DateTimeOffset.UtcNow));
        }
    }

    // The cookie alone opens nothing: without the proof the page keeps for its
    // own origin, or with another session's, its copy is nobody, and cannot
    // even open the live channel. The person it was taken from stays signed
    // in. A browser sends the cookie to every port of the host. Risk: another
    // account's server on DataRelay's computer, opened once in a signed-in
    // browser, acting as that person.
    [Theory]
    [InlineData("GET", "/api/state")]
    [InlineData("POST", "/hub/live/negotiate?negotiateVersion=1")]
    public async Task ACookieWithoutItsProof_IsNobody_AndSignsNobodyOut(string method, string path)
    {
        await Host.AdminAsync();
        SessionCopy session = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);
        SessionCopy other = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);

        HttpResponseMessage alone = await AsAsync(new HttpMethod(method), path, session with { Proof = "" });
        HttpResponseMessage mixed = await AsAsync(new HttpMethod(method), path, session with { Proof = other.Proof });

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (alone.StatusCode, mixed.StatusCode));
        Assert.False(alone.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.OK, (await AsAsync(new HttpMethod(method), path, session)).StatusCode);
    }

    // A request carrying a session by hand, as a copy of it would be used.
    private async Task<HttpResponseMessage> AsAsync(HttpMethod method, string path, SessionCopy session)
    {
        using var request = new HttpRequestMessage(method, path);
        session.SendWith(request);
        return await Host.NewCookielessClient().SendAsync(request, Ct);
    }

    private static async Task<JsonElement> AccessAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/access", Ct);
}
