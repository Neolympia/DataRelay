using System.Net;
using System.Text.Json;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Credentials;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The credentials kept encrypted as the studio offers them, against the
// product as it runs.
public sealed class CredentialApiTest : IAsyncLifetime
{
    private const string IntegratorName = "Plant";
    private const string AccountPassword = "a long enough secret";
    private const string Value = "sql01;Plant;dr;UnaPasswordRiconoscibile";

    private StudioHost? _host;
    private HttpClient? _integrator;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private HttpClient Integrator => _integrator ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync();
        _integrator = await _host.SignedInAsync(IntegratorName, AccountPassword, Role.Integrator);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // The names a new credential's connection holds (its server and its
    // database, as the provider reads them) become known to the log aliases
    // when it is set: from then on a log line that mentions them shows aliases,
    // and the login's password never reaches an alias. A name learnt only when
    // a station first logged it would show in the lines written before.
    [Fact]
    public async Task ACredentialSet_TeachesTheLogAliasesItsServerAndDatabase()
    {
        LogAliases aliases = Host.Service<LogAliases>();
        Assert.True(aliases.Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal)));
        Assert.Equal("cannot reach sql01 on Plant", aliases.Hide("cannot reach sql01 on Plant"));

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(Integrator, "PlantDb", Value)).StatusCode);

        string hidden = aliases.Hide("cannot reach sql01 on Plant");
        Assert.DoesNotContain("sql01", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("Plant", hidden, StringComparison.Ordinal);
        Assert.Contains(aliases.AliasOf("sql01"), hidden, StringComparison.Ordinal);
    }

    // Only the integrator and the steps above it read the list, set or
    // remove a credential, and nobody without a session; tried with every
    // role below - observer, operator, maintainer - and the auditor. The
    // value decides which database the line writes to, so it goes with
    // editing the plant.
    [Fact]
    public async Task OnlyTheIntegratorAndAbove_ManageCredentials()
    {
        Role[] others = [Role.Observer, Role.Operator, Role.Maintainer, Role.Auditor];
        foreach (Role role in others)
        {
            HttpClient refused = await Host.SignedInAsync(role.ToString(), AccountPassword, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/credentials", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(refused, "PlantDb", Value)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await RemoveAsync(refused, "PlantDb")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/credentials/standings", Ct)).StatusCode);
        }

        HttpClient nobody = Host.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync("/api/credentials", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAsync(nobody, "PlantDb", Value)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RemoveAsync(nobody, "PlantDb")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Integrator.GetAsync("/api/credentials", Ct)).StatusCode);
    }

    // A value set is what the resolver then gives the engine, for the provider
    // it was set for, and it appears in no answer and nowhere in the audit
    // log, which has one entry for each change naming the credential, its
    // provider and who made it. A value that came back could be read by
    // anyone who gets at a session; one in the log would be copied to the
    // syslog server.
    [Fact]
    public async Task AValueSet_ReachesTheEngineAndNoAnswerOrLog()
    {
        HttpResponseMessage set = await SetAsync(Integrator, "PlantDb", Value);

        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.DoesNotContain("UnaPasswordRiconoscibile", await set.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.DoesNotContain("UnaPasswordRiconoscibile", await Integrator.GetStringAsync("/api/credentials", Ct), StringComparison.Ordinal);
        Credential kept = Host.Service<ISecretResolver>().Resolve("PlantDb")!;
        Assert.Equal((TestStation.Provider, Value), (kept.Provider, kept.Connection.Reveal()));

        AuditEntry entry = Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct), each => each.Action == AuditAction.CredentialSet);
        Assert.Equal(("PLANTDB", TestStation.Provider), (entry.Target, entry.Detail));
        foreach (string file in Directory.GetFiles(Host.AuditDirectory))
        {
            Assert.DoesNotContain("UnaPasswordRiconoscibile", await File.ReadAllTextAsync(file, Ct), StringComparison.Ordinal);
        }
    }

    // The entry of a credential set or removed says which server, database and
    // login it opened before and opens now, field by field; one that only
    // changes the password lists none, and no password is in any. Tried with
    // a new credential, another server, another password alone and the
    // removal. Risk: a line's data sent to another server, with an entry that
    // says only that a credential was set.
    [Fact]
    public async Task WhereACredentialConnects_IsInTheLog_BeforeAndAfter()
    {
        await SetAsync(Integrator, "PlantDb", Value);
        await SetAsync(Integrator, "PlantDb", "sql66;Plant;dr;UnaPasswordRiconoscibile");
        await SetAsync(Integrator, "PlantDb", "sql66;Plant;dr;UnAltraPassword");
        await RemoveAsync(Integrator, "PlantDb");

        AuditEntry[] entries = [.. (await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct))
            .Where(entry => entry.Action is AuditAction.CredentialSet or AuditAction.CredentialRemoved)
            .OrderBy(entry => entry.Sequence)];

        Assert.Equal(4, entries.Length);
        Assert.Contains(new AuditChange("server", null, "sql01"), entries[0].Changes!);
        Assert.Contains(new AuditChange("database", null, "Plant"), entries[0].Changes!);
        Assert.Contains(new AuditChange("login", null, "dr"), entries[0].Changes!);
        Assert.Equal([new AuditChange("server", "sql01", "sql66")], entries[1].Changes!);
        Assert.Null(entries[2].Changes);
        Assert.Contains(new AuditChange("server", "sql66", null), entries[3].Changes!);
        Assert.DoesNotContain("Password", string.Concat(entries.SelectMany(entry => entry.Changes ?? []).Select(change => change.Before + change.After)), StringComparison.Ordinal);
    }

    // The standby server a credential goes to when the first does not answer
    // is named in the entry as the first is, and options that change beside
    // others already there are said to have changed, without quoting them.
    // Tried on a credential that has options from the start, adding a standby
    // server, then changing an option, then the password alone. Risk: a login
    // and a line's data sent to a server the audit log never names.
    [Fact]
    public async Task AStandbyServerAndOtherOptions_AreInTheLog()
    {
        foreach (string value in new[] { "sql01;Plant;dr;a;-;spn-one", "sql01;Plant;dr;a;sql66;spn-one", "sql01;Plant;dr;a;sql66;spn-two", "sql01;Plant;dr;b;sql66;spn-two" })
        {
            Assert.Equal(HttpStatusCode.OK, (await SetAsync(Integrator, "PlantDb", value)).StatusCode);
        }

        IReadOnlyList<AuditChange>?[] changes = [.. (await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct))
            .Where(entry => entry.Action is AuditAction.CredentialSet)
            .OrderBy(entry => entry.Sequence)
            .Select(entry => entry.Changes)];

        Assert.Contains(new AuditChange("otherSettings", null, "true"), changes[0]!);
        Assert.Equal([new AuditChange("standbyServer", null, "sql66")], changes[1]!);
        Assert.Equal([new AuditChange("otherSettings", "true", "changed")], changes[2]!);
        Assert.Null(changes[3]);
        Assert.DoesNotContain("spn", string.Concat(changes.SelectMany(each => each ?? []).Select(change => change.Before + change.After)), StringComparison.Ordinal);
    }

    // A database filled in by its parts is kept as the connection its provider
    // makes of them, a login left out meaning the account DataRelay runs as,
    // and the list tells the parts back without the password; parts missing,
    // or a login without its password, are refused with their code and keep
    // nothing. Risk: a form whose fields are kept as another connection than
    // the one they say, or a password told back to the page.
    [Fact]
    public async Task ADatabaseFilledInByItsParts_IsKeptAndToldBackWithoutItsPassword()
    {
        HttpResponseMessage set = await PutAsync(Integrator, "PlantDb", new { provider = TestStation.Provider, server = " sql01 ", database = "Plant", login = "dr", password = "UnaPasswordRiconoscibile" });
        await PutAsync(Integrator, "OwnAccount", new { provider = TestStation.Provider, server = "sql02", database = "Plant", login = " " });
        HttpResponseMessage noDatabase = await PutAsync(Integrator, "Refused", new { provider = TestStation.Provider, server = "sql01" });
        HttpResponseMessage noPassword = await PutAsync(Integrator, "Refused", new { provider = TestStation.Provider, server = "sql01", database = "Plant", login = "dr" });

        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(Value, Host.Service<ISecretResolver>().Resolve("PlantDb")!.Connection.Reveal());
        Assert.Contains("credentials.partsMissing", await noDatabase.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains("credentials.passwordMissing", await noPassword.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        string text = await Integrator.GetStringAsync("/api/credentials", Ct);
        Assert.DoesNotContain("UnaPasswordRiconoscibile", text, StringComparison.Ordinal);
        Assert.Equal(
            [new ConnectionParts("sql02", "Plant", null, false), new ConnectionParts("sql01", "Plant", "dr", false)],
            JsonSerializer.Deserialize<CredentialList>(text, StudioJson)!.Credentials.Select(each => each.Connection!.Parts));
    }

    // A connection typed and not kept is tried as it stands and leaves nothing
    // behind, neither a credential nor an entry in the audit log, and one that
    // is kept is asked by its name; a name not kept is not found. Risk: a trial
    // that replaces the credential the line runs with.
    [Fact]
    public async Task AConnectionTried_IsNotKept()
    {
        HttpResponseMessage tried = await StudioHost.PostAsync(Integrator, "/api/credentials/check", new { provider = TestStation.Provider, value = Value });
        bool nothingKept = Host.Service<SealedSecrets>().Names().Count == 0;
        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct);
        HttpResponseMessage notKept = await StudioHost.PostAsync(Integrator, "/api/credentials/PlantDb/check");
        await SetAsync(Integrator, "PlantDb", Value);
        HttpResponseMessage kept = await StudioHost.PostAsync(Integrator, "/api/credentials/PlantDb/check");

        Assert.Equal(ConnectionStanding.Online, (await tried.Content.ReadFromJsonAsync<ConnectionAnswer>(StudioJson, Ct))!.Standing);
        Assert.True(nothingKept);
        Assert.DoesNotContain(entries, entry => entry.Action == AuditAction.CredentialSet);
        Assert.Equal(HttpStatusCode.NotFound, notKept.StatusCode);
        Assert.Equal(ConnectionStanding.Online, (await kept.Content.ReadFromJsonAsync<DatabaseStanding>(StudioJson, Ct))!.Standing);
    }

    // What a page left open asks for by itself does not lengthen its person's
    // session, while any request the person makes does; tried with every list
    // a page asks again on a timer, with the live channel, which is made of
    // requests where no WebSocket gets through, and with who is signed in,
    // asked by a page nobody touched and by one somebody did, past half of the
    // idle time, when the cookie is renewed. Risk: a page forgotten open on a
    // panel that never signs its integrator out.
    [Theory]
    [InlineData("GET", "/api/access", true)]
    [InlineData("GET", "/api/credentials/standings")]
    [InlineData("GET", "/api/certificates")]
    [InlineData("GET", "/api/audit-copy")]
    [InlineData("GET", "/api/search")]
    [InlineData("GET", "/api/plcs")]
    [InlineData("GET", "/api/stations")]
    [InlineData("POST", "/hub/live/negotiate?negotiateVersion=1")]
    public async Task WhatThePageAsksByItself_DoesNotLengthenTheSession(string method, string asked, bool unattended = false)
    {
        var clock = new ManualClock();
        Host.Service<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme).TimeProvider = clock;
        SessionCopy session = await Host.SessionCopyAsync(StudioHost.AdminName, StudioHost.AdminPassword);
        clock.Advance(TimeSpan.FromMinutes(20));

        Assert.False(await RenewsAsync(new HttpMethod(method), asked, unattended));
        Assert.True(await RenewsAsync(HttpMethod.Get, unattended ? asked : "/api/credentials"));

        async Task<bool> RenewsAsync(HttpMethod by, string path, bool unattended = false)
        {
            using var request = new HttpRequestMessage(by, path);
            session.SendWith(request);
            if (unattended)
            {
                request.Headers.Add("X-DataRelay-Unattended", "1");
            }

            using HttpResponseMessage response = await Host.NewCookielessClient().SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return response.Headers.Contains("Set-Cookie");
        }
    }

    // Removing takes the value away with its own entry in the log, and asking
    // to remove what is not kept is refused with its code and recorded
    // nowhere. A log listing removals that removed nothing would say the
    // opposite of what happened, and a refusal without its code would reach
    // the page with no words of its own.
    [Fact]
    public async Task Removing_IsRecorded_AndWhatIsNotKeptIsRefused()
    {
        await SetAsync(Integrator, "PlantDb", Value);

        Assert.Equal(HttpStatusCode.OK, (await RemoveAsync(Integrator, "PlantDb")).StatusCode);

        Assert.Null(Host.Service<ISecretResolver>().Resolve("PlantDb"));
        HttpResponseMessage notKept = await RemoveAsync(Integrator, "PlantDb");
        Assert.Equal(HttpStatusCode.NotFound, notKept.StatusCode);
        Assert.Equal("credentials.notFound", (await notKept.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct);
        Assert.Single(entries, each => each.Action == AuditAction.CredentialRemoved);
    }

    // What is refused leaves nothing behind and repeats nothing typed; tried
    // with no value, an empty one, plain words, one turning encryption off,
    // no provider or one DataRelay does not have, and names climbing out of
    // the folder or holding a space.
    // An answer quoting a refused value would show a mistyped password on the
    // screen and in whatever logs the response; a credential kept for no
    // provider, or a guessed one, could reach a database it was not meant for.
    [Theory]
    [InlineData("PlantDb", TestStation.Provider, null, "credentials.valueMissing")]
    [InlineData("PlantDb", TestStation.Provider, "", "credentials.valueMissing")]
    [InlineData("PlantDb", TestStation.Provider, "UnaPasswordRiconoscibile", "credentials.valueMalformed")]
    [InlineData("PlantDb", TestStation.Provider, Value + ";plain", "credentials.valueUnencrypted")]
    [InlineData("PlantDb", null, Value, "credentials.providerUnknown")]
    [InlineData("PlantDb", "Oracle", Value, "credentials.providerUnknown")]
    [InlineData("..%5Cx", TestStation.Provider, Value, "credentials.nameInvalid")]
    [InlineData("a%20b", TestStation.Provider, Value, "credentials.nameInvalid")]
    public async Task WhatIsRefused_LeavesNothingAndRepeatsNothing(string name, string? provider, string? value, string code)
    {
        int before = (await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct)).Count;

        HttpResponseMessage response = await SetAsync(Integrator, name, value, provider);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(code, JsonElement.Parse(answer).GetProperty("code").GetString());
        Assert.DoesNotContain("UnaPasswordRiconoscibile", answer, StringComparison.Ordinal);
        Assert.Empty(Host.Service<SealedSecrets>().Names());
        Assert.Equal(before, (await Host.Audit.FindAsync(new AuditQuery(Actor: IntegratorName), Ct)).Count);
    }

    // Where nothing can keep the data key, the studio is refused before it is
    // built, with the reason the start gives: the accounts, like the
    // credentials, are kept only encrypted, and a studio nobody could be given
    // an account in would only look as if it worked. Tried without a keeper,
    // and with one, which is not refused.
    [Fact]
    public void WithoutAKeeper_TheStudioDoesNotStart()
    {
        string? refused = StudioApp.WhyNoStart(new DataSeal(Host.Secrets, keeper: null));

        Assert.Contains("keeps the key", refused, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => StudioApp.BuildWeb(Host.Service<EngineStartup>() with { Seal = new DataSeal(Host.Secrets, keeper: null) }, Host.Users, Host.Audit, Host.Data, new Secret("the data key's HTTPS password"), new Listening(LocalChannel.Of(Host.Data), "http://127.0.0.1:0"), Host.Protocols, new SlotKeeper(new PlainKeyKeeper()), CheapHashing.Files));
        Assert.Null(StudioApp.WhyNoStart(Host.Service<EngineStartup>().Seal));
    }

    // The list holds what the stations name and what is kept, once each however
    // it is spelled, with the stations that use it, whether it is kept and for
    // which provider, beside the providers one can be set for; tried with two
    // stations spelling one name differently, a station naming one never set,
    // and a credential no station names. A credential missing from the list
    // could not be set before the station that needs it can start.
    [Fact]
    public async Task TheList_JoinsStationsAndWhatIsKept()
    {
        WriteStation("line1", "CredentialListTest");
        WriteStation("line2", "CREDENTIALLISTTEST");
        WriteStation("line3", "CredentialListUnset");
        await SetAsync(Integrator, "CredentialListTest", Value);
        await SetAsync(Integrator, "NobodyNamesThis", Value);

        CredentialList list = (await Integrator.GetFromJsonAsync<CredentialList>("/api/credentials", StudioJson, Ct))!;

        Assert.Equal([new ProviderView(TestStation.Provider, TestCatalog.Provider.Label)], list.Providers);
        Assert.Equal(["CredentialListTest", "CredentialListUnset", "NOBODYNAMESTHIS"], list.Credentials.Select(each => each.Name));
        CredentialView both = list.Credentials[0];
        Assert.Equal((SealedState.Sealed, TestStation.Provider), (both.State, both.Provider));
        Assert.Equal(["line1", "line2"], both.Stations);
        CredentialView unset = list.Credentials[1];
        Assert.Equal((SealedState.Absent, null), (unset.State, unset.Provider));
        Assert.Equal(["line3"], unset.Stations);
        Assert.Empty(list.Credentials[2].Stations);
    }

    private static readonly JsonSerializerOptions StudioJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private void WriteStation(string id, string credential) =>
        Host.SealStation(id, $$"""{ "name": "{{id}}", "database": { "credential": "{{credential}}", "test": {} } }""");

    // With a key that stops opening while the studio runs, the list says so, a
    // save is refused with a code the page translates, and the key file is
    // left byte for byte. Saving over it would lose every credential for good,
    // when the fault may be temporary.
    [Fact]
    public async Task AKeyThatStopsOpening_RefusesASave_AndIsLeftAsItIs()
    {
        string keyFile = Path.Combine(Host.Data, "secrets", "data.key");
        await SetAsync(Integrator, "PlantDb", Value);
        await File.WriteAllBytesAsync(keyFile, [1, 2, 3], Ct);

        Assert.Equal(DataKeyState.Unreadable, (await Integrator.GetFromJsonAsync<CredentialList>("/api/credentials", StudioJson, Ct))!.KeyState);
        HttpResponseMessage refused = await SetAsync(Integrator, "PlantDb", Value);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("credentials.keyUnreadable", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(keyFile, Ct));
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string name, string? value, string? provider = TestStation.Provider) =>
        PutAsync(client, name, new { provider, value });

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, string name, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/credentials/" + name) { Content = JsonContent.Create(body) };
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> RemoveAsync(HttpClient client, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/credentials/" + name);
        return await client.SendAsync(request, Ct);
    }
}
