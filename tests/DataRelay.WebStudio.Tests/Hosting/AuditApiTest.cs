using System.Net;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The audit log as the auditor reads it, against the product as it runs.
public sealed class AuditApiTest : IAsyncLifetime
{
    private StudioHost? _host;
    private HttpClient? _admin;
    private HttpClient? _auditor;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private HttpClient Admin => _admin ?? throw new InvalidOperationException("Not started.");

    private HttpClient Auditor => _auditor ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync();
        _admin = await _host.AdminAsync();
        _auditor = await _host.SignedInAsync("Checker", "a long enough secret", Role.Auditor);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // The auditor reads the log, and so do the administrator and the owner,
    // who answer for the installation; the integrator and every step below,
    // who configure and run the plant, do not, nor anybody without a session.
    // Tried with the auditor, the owner and an integrator.
    [Fact]
    public async Task TheAuditorAndThoseWhoManageAccounts_ReadTheLog()
    {
        JsonElement page = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit", Ct);
        JsonElement newest = page.GetProperty("entries")[0].GetProperty("entry");
        HttpClient integrator = await Host.SignedInAsync("Builder", "a long enough secret", Role.Integrator);

        Assert.Equal("SignedIn", newest.GetProperty("action").GetString());
        Assert.Equal("Checker", newest.GetProperty("actor").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Admin.GetAsync("/api/audit/verify", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await integrator.GetAsync("/api/audit", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await integrator.GetAsync("/api/audit/verify", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.NewClient().GetAsync("/api/audit", Ct)).StatusCode);
    }

    // The log is read newest first, a page at a time, going back with the
    // next of the page before, handed back as it came, until a page says
    // there is nothing older; a next nobody was given is refused.
    [Fact]
    public async Task Pages_GoBackwardsUntilThereIsNoNext()
    {
        JsonElement first = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit?limit=2", Ct);
        string next = first.GetProperty("next").GetString()!;
        JsonElement second = await Auditor.GetFromJsonAsync<JsonElement>($"/api/audit?limit=2&before={Uri.EscapeDataString(next)}", Ct);

        Assert.Equal([3L, 2L], Sequences(first));
        Assert.Equal([1L], Sequences(second));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("next").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await Auditor.GetAsync("/api/audit?before=42", Ct)).StatusCode);
    }

    // A page that ends the log exactly, as many entries left as the limit,
    // has no next: one entry more than the page holds is looked for before
    // saying there is a page after it. Tried with the three entries of the
    // log and a limit of three. Risk: a page or an assistant sent to ask for
    // a page that is always empty.
    [Fact]
    public async Task APageThatEndsTheLogExactly_HasNoNext()
    {
        JsonElement page = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit?limit=3", Ct);

        Assert.Equal([3L, 2L, 1L], Sequences(page));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("next").ValueKind);
    }

    // An auditor narrows the log by action, actor and period in the address
    // itself, and an action that does not exist is a bad request rather than
    // an empty answer that looks like nothing happened.
    [Fact]
    public async Task Filters_TravelInTheQuery()
    {
        JsonElement created = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit?action=AccountCreated&actor=admin", Ct);

        Assert.Equal([2L, 1L], Sequences(created));
        Assert.Equal(HttpStatusCode.BadRequest, (await Auditor.GetAsync("/api/audit?action=Nonsense", Ct)).StatusCode);
    }

    // Verifying the log over the API says whether it is intact and, when it
    // is not, which kind of damage and at which line.
    [Fact]
    public async Task Verify_SaysWhereTheLogWasEdited()
    {
        JsonElement intact = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit/verify", Ct);
        string file = Directory.GetFiles(Host.AuditDirectory, "audit-*.sealed").Single();
        string[] lines = SealedAuditLines.Open(Host.Seal, file);
        lines[1] = lines[1].Replace("Checker", "Nobody", StringComparison.Ordinal);
        SealedAuditLines.Write(Host.Seal, file, lines);

        JsonElement edited = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit/verify", Ct);
        JsonElement problem = edited.GetProperty("problems")[0];

        Assert.True(intact.GetProperty("intact").GetBoolean());
        Assert.Equal(3, intact.GetProperty("entries").GetInt64());
        Assert.False(edited.GetProperty("intact").GetBoolean());
        Assert.Equal(("Altered", 2), (problem.GetProperty("kind").GetString(), problem.GetProperty("line").GetInt32()));
    }

    // Whoever reads the log sees at once which entries are not the ones that
    // were written, without having to run the verification.
    [Fact]
    public async Task EachEntry_SaysWhetherItIsTheOneThatWasWritten()
    {
        string file = Directory.GetFiles(Host.AuditDirectory, "audit-*.sealed").Single();
        string[] lines = SealedAuditLines.Open(Host.Seal, file);
        lines[1] = lines[1].Replace("Checker", "Nobody", StringComparison.Ordinal);
        SealedAuditLines.Write(Host.Seal, file, lines);

        JsonElement page = await Auditor.GetFromJsonAsync<JsonElement>("/api/audit", Ct);
        Dictionary<long, bool> intact = page.GetProperty("entries").EnumerateArray().ToDictionary(
            item => item.GetProperty("entry").GetProperty("sequence").GetInt64(),
            item => item.GetProperty("intact").GetBoolean());

        Assert.Equal(new Dictionary<long, bool> { [3] = true, [2] = false, [1] = true }, intact);
    }

    private static long[] Sequences(JsonElement page) =>
        [.. page.GetProperty("entries").EnumerateArray().Select(item => item.GetProperty("entry").GetProperty("sequence").GetInt64())];
}
