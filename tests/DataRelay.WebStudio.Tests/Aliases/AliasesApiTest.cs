using System.Net;
using System.Text.Json;
using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Aliases;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Aliases;

// Pasted logs told back from their aliases, against the studio as it runs.
public sealed class AliasesApiTest : SignedInAdministrator
{
    private const string Path = "/api/aliases/translate";
    private const string Station = "Pressa linea 4";
    private const string SqlServer = "sql-stabilimento.example";
    private const string Unknown = "alias-00000000";

    // By role, only the administrator, the owner and the auditor tell aliases
    // back, and nobody without a session: the answer names the plant's
    // stations, PLCs and SQL servers. Tried with every other role - observer,
    // operator, maintainer, integrator - with no session, and with the
    // auditor and the administrator.
    [Fact]
    public async Task OnlyTheAdministratorAndTheAuditor_TellAliasesBack()
    {
        LogAliases aliases = Begin();
        aliases.Know(Station);
        object body = new { text = aliases.AliasOf(Station) };

        Role[] others = [Role.Observer, Role.Operator, Role.Maintainer, Role.Integrator];
        foreach (Role role in others)
        {
            HttpClient refused = await Host.SignedInAsync(role.ToString(), AccountPassword, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(refused, Path, body)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await StudioHost.PostAsync(Host.NewClient(), Path, body)).StatusCode);
        HttpClient auditor = await Host.SignedInAsync("Auditor", AccountPassword, Role.Auditor);
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(auditor, Path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(Admin, Path, body)).StatusCode);
    }

    // A request without the studio's header is refused before anything is
    // told back or recorded: a form on another site could otherwise make a
    // signed-in browser send logs, and the log would gain an entry nobody
    // asked for.
    [Fact]
    public async Task WithoutTheStudiosHeader_NothingIsToldBack()
    {
        LogAliases aliases = Begin();
        aliases.Know(Station);
        long before = await NewestSequenceAsync();

        HttpResponseMessage response = await Host.ForeignPageOf(Admin).PostAsJsonAsync(Path, new { text = aliases.AliasOf(Station) }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(Station, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(before, await NewestSequenceAsync());
    }

    // Every alias the dictionary holds comes back followed by its value, an
    // alias it does not hold stays as it is, and the rest of the text is
    // untouched; the answer counts the aliases told back, each once. The
    // translation is recorded with who made it and the aliases told back,
    // each once and in order, and neither the values nor the text appear
    // anywhere in the log. Tried with a station's name twice, a SQL server's
    // once and an unknown alias, over two lines. A log that kept the values
    // would hold what the aliases keep out of the process logs.
    [Fact]
    public async Task KnownAliasesAreToldBack_AndRecordedWithoutTheirValues()
    {
        LogAliases aliases = Begin();
        aliases.Know([Station, SqlServer]);
        string station = aliases.AliasOf(Station);
        string sql = aliases.AliasOf(SqlServer);
        string text = $"Station {station} down; {Unknown} left\nStation {station} on {sql} again";

        HttpResponseMessage response = await StudioHost.PostAsync(Admin, Path, new { text });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement answer = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            $"Station {station} ({Station}) down; {Unknown} left\nStation {station} ({Station}) on {sql} ({SqlServer}) again",
            answer.GetProperty("text").GetString());
        Assert.Equal(2, answer.GetProperty("toldBack").GetInt32());

        AuditEntry entry = Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Actor: AdminName), Ct), each => each.Action == AuditAction.LogsTranslated);
        Assert.Equal(string.Join(", ", new[] { station, sql }.Order(StringComparer.Ordinal)), entry.Detail);
        string everyEntry = JsonSerializer.Serialize(await Host.Audit.FindAsync(new AuditQuery(), Ct));
        Assert.DoesNotContain(Station, everyEntry, StringComparison.Ordinal);
        Assert.DoesNotContain(SqlServer, everyEntry, StringComparison.Ordinal);
        Assert.DoesNotContain(Unknown, everyEntry, StringComparison.Ordinal);
    }

    // A text that tells no alias back comes back as it was and is not
    // recorded: it revealed nothing, and an entry for each look at a log
    // with no known name would bury the ones that did. Tried with an
    // unknown alias and with an empty text.
    [Fact]
    public async Task ATextTellingNothingBack_IsNotRecorded()
    {
        Begin();
        long before = await NewestSequenceAsync();

        foreach (string text in new[] { $"Station {Unknown} down", string.Empty })
        {
            JsonElement answer = await (await StudioHost.PostAsync(Admin, Path, new { text })).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(text, answer.GetProperty("text").GetString());
            Assert.Equal(0, answer.GetProperty("toldBack").GetInt32());
        }

        Assert.Equal(before, await NewestSequenceAsync());
    }

    // With a dictionary that will not open, or aliases never begun, the
    // request is refused with aliases.unavailable and 503, nothing told back
    // and nothing recorded; tried with a file of garbage and with no Begin.
    // Lines handed back untranslated would read as if no alias were known.
    [Fact]
    public async Task WithoutADictionary_TheRequestIsRefused()
    {
        long before = await NewestSequenceAsync();
        await AssertUnavailableAsync();

        File.WriteAllBytes(LogAliases.SealedIn(Host.Data, Host.Seal).PathOf(LogAliases.DictionaryName), [1, 2, 3, 4, 5]);
        Begin();
        await AssertUnavailableAsync();

        Assert.Equal(before, await NewestSequenceAsync());
    }

    // A body past AliasesEndpoints.MaxBodyBytes is refused before it is
    // read: a request must cost no more than its size allows.
    [Fact]
    public async Task ABodyPastTheLimit_IsRefusedBeforeItIsRead()
    {
        Begin();

        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = JsonContent.Create(new { text = new string('a', AliasesEndpoints.MaxBodyBytes) }) };
        // The client asks before it sends the body: one still sending when
        // the refusal closes the connection may never read the answer.
        request.Headers.ExpectContinue = true;

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Admin.SendAsync(request, TestContext.Current.CancellationToken)).StatusCode);
    }

    private LogAliases Begin()
    {
        LogAliases aliases = Host.Service<LogAliases>();
        aliases.Begin(Host.Seal, LogAliases.SealedIn(Host.Data, Host.Seal));
        return aliases;
    }

    private async Task AssertUnavailableAsync()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Admin, Path, new { text = Unknown });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("aliases.unavailable", refusal.GetProperty("code").GetString());
    }
}
