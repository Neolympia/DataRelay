using System.Net;
using System.Text;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The product started the way Program.cs starts it, on a configuration that
// is partly broken: it has to come up, and say what it left out.
public sealed class StudioAppTest : IAsyncLifetime
{
    private StudioHost? _host;
    private HttpClient? _client;

    private HttpClient Client => _client ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync(stations => File.WriteAllTextAsync(Path.Combine(stations, "broken.json"), "{ nope", Ct));
        _client = await _host.AdminAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // A station file that cannot be loaded does not stop the studio; the
    // configuration lists it by file name with the reason. Otherwise one
    // broken file would hide the rest of the plant or fail without a word.
    [Fact]
    public async Task Configuration_ListsWhatWasLeftOutAndWhy()
    {
        JsonElement configuration = await Client.GetFromJsonAsync<JsonElement>("/api/configuration", Ct);

        JsonElement problem = Assert.Single(configuration.GetProperty("problems").EnumerateArray());
        Assert.Equal("broken.sealed", problem.GetProperty("file").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("message").GetString()));
    }

    // Every answer, the page included, forbids being framed by another site,
    // being read as a type other than the one declared, passing the studio's
    // address on to sites a link leads to, running any script that is not
    // one of the studio's own files, using the camera, the microphone or the
    // position, and sharing its window with a page of another site that
    // opened it or that it opens. Each is a way in for a page of somebody
    // else's into a session of the studio.
    [Theory]
    [InlineData("/")]
    [InlineData("/api/access")]
    public async Task EveryAnswer_CarriesTheBrowserSafeguards(string path)
    {
        HttpResponseMessage response = await _host!.NewClient().GetAsync(path, Ct);

        Assert.Equal("nosniff", string.Join(",", response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", string.Join(",", response.Headers.GetValues("X-Frame-Options")));
        string policy = string.Join(",", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("script-src 'self';", policy, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("base-uri 'none'", policy, StringComparison.Ordinal);
        Assert.Equal("no-referrer", string.Join(",", response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("camera=(), microphone=(), geolocation=()", string.Join(",", response.Headers.GetValues("Permissions-Policy")));
        Assert.Equal("same-origin", string.Join(",", response.Headers.GetValues("Cross-Origin-Opener-Policy")));
    }

    // The page's own address, and any route of the page, is asked again at
    // each opening (no-cache), and a file under /assets that is not there is
    // not kept at all: a page kept from before an update would name files
    // that are gone, and a name kept as missing might be served later. The
    // year a file found under /assets is kept is tried in the browser, on the
    // built page, which the tests' studio does not carry.
    [Theory]
    [InlineData("/", true)]
    [InlineData("/stations", true)]
    [InlineData("/assets/nothing-here.js", false)]
    public async Task ThePage_IsAskedAgain_AMissingFileIsNotKept(string path, bool noCache)
    {
        HttpResponseMessage response = await _host!.NewClient().GetAsync(path, Ct);

        Assert.Equal(noCache, response.Headers.CacheControl?.NoCache ?? false);
        Assert.Null(response.Headers.CacheControl?.MaxAge);
    }

    // Every answer under /api and /hub forbids browsers and proxies to keep
    // it (Cache-Control: no-store), refusals included; the page's own files
    // do not. Tried with the state read with a session and without one
    // (refused), an API path that does not exist, the live channel's
    // negotiation with a session and without one (refused), and the page. A
    // cached answer would hand the plant's names and accounts to the next
    // person at a shared computer or behind a proxy.
    [Theory]
    [InlineData("GET", "/api/state", true, true)]
    [InlineData("GET", "/api/state", false, true)]
    [InlineData("GET", "/api/nothing-here", true, true)]
    [InlineData("POST", "/hub/live/negotiate?negotiateVersion=1", true, true)]
    [InlineData("POST", "/hub/live/negotiate?negotiateVersion=1", false, true)]
    [InlineData("GET", "/", false, false)]
    public async Task ApiAnswers_AreNeverKept_ThePageMayBe(string method, string path, bool withSession, bool noStore)
    {
        HttpClient client = withSession ? Client : _host!.NewClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        HttpResponseMessage response = await client.SendAsync(request, Ct);

        Assert.Equal(noStore, response.Headers.CacheControl?.NoStore ?? false);
    }

    // With no station running, the state is still served, with an empty list.
    // The dashboard must be able to show an empty plant instead of an error.
    [Fact]
    public async Task State_IsServedEvenWithNothingRunning()
    {
        JsonElement state = await Client.GetFromJsonAsync<JsonElement>("/api/state", Ct);

        Assert.Empty(state.GetProperty("stations").EnumerateArray());
    }

    // Any page in the same browser can post to localhost; only the studio's
    // own page sends the header.
    [Fact]
    public async Task Changes_WithoutTheStudiosHeader_AreRefused_EvenWithASession()
    {
        using HttpContent body = Station();
        HttpResponseMessage response = await _host!.ForeignPageOf(Client).PutAsync("/api/stations/line1", body, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(await StationIdsAsync(), id => id == "line1");
    }

    // A save keeps the file; applying a station that cannot run answers
    // unprocessable with the errors and the path of the field, not a generic
    // failure. The page shows each error beside its field, and a caller can
    // tell a bad station from a server fault.
    [Fact]
    public async Task Save_ThenApply_AnswersWithTheErrorsAndTheRightStatus()
    {
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/stations/line1") { Content = Station() };
        HttpResponseMessage saved = await Client.SendAsync(save, Ct);

        // The credential the station names is not set in this process, so
        // the file is kept but cannot go online.
        HttpResponseMessage applied = await StudioHost.PostAsync(Client, "/api/stations/line1/apply", new { reason = "First start" });
        JsonElement errors = (await applied.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Contains("line1", await StationIdsAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, applied.StatusCode);
        Assert.Equal(DatabaseLink.CredentialPath, errors[0].GetProperty("path").GetString());
    }

    // Changing what runs on the plant has to say why: applying with no reason
    // is a bad request that names the missing field, and nothing runs.
    [Fact]
    public async Task Apply_WithoutAReason_IsABadRequest()
    {
        HttpResponseMessage applied = await StudioHost.PostAsync(Client, "/api/stations/line1/apply");
        JsonElement errors = (await applied.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, applied.StatusCode);
        Assert.Equal("Reason", errors[0].GetProperty("path").GetString());
    }

    // With the audit log unwritable no change to a station is made: the
    // answer is 503 with its own code, since the fault is the server's and
    // passes once the disk is back.
    [Fact]
    public async Task WhenTheAuditLogCannotBeWritten_AChangeIsRefusedAndNotMade()
    {
        await BlockTheAuditLogAsync();
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/stations/line1") { Content = Station() };

        HttpResponseMessage saved = await Client.SendAsync(save, Ct);
        JsonElement refusal = await saved.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, saved.StatusCode);
        Assert.Equal("audit.unavailable", refusal.GetProperty("code").GetString());
        Assert.DoesNotContain("line1", await StationIdsAsync());
    }

    // Signing in is recorded too, so when the log cannot be written nobody
    // signs in: no session cookie is handed out that the log does not know
    // of.
    [Fact]
    public async Task WhenTheAuditLogCannotBeWritten_NobodySignsIn()
    {
        await BlockTheAuditLogAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(
            _host!.NewClient(), "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    // Starting creates the configuration folder if it is missing, with its
    // parents. A plant with nothing configured yet starts from an empty
    // folder, so a missing one must not stop the start.
    [Fact]
    public void EnsureConfigurationDirectory_CreatesAMissingFolder()
    {
        string root = Directory.CreateTempSubdirectory("datarelay-ensure-").FullName;
        string folder = Path.Combine(root, "fresh", "stations");

        StudioApp.EnsureConfigurationDirectory(folder);

        Assert.True(Directory.Exists(folder));
        Directory.Delete(root, recursive: true);
    }

    // A file standing where the log's folder should be is a disk nobody can
    // write to, as far as the log can tell.
    private async Task BlockTheAuditLogAsync()
    {
        if (Directory.Exists(_host!.AuditDirectory))
        {
            Directory.Delete(_host.AuditDirectory, recursive: true);
        }

        await File.WriteAllTextAsync(_host.AuditDirectory, "blocked", Ct);
    }

    private static StringContent Station() =>
        new(StationConfigJson.Serialize(TestStation.Config().UsingCredential("StudioAppTestUnset")), Encoding.UTF8, "application/json");

    private async Task<IEnumerable<string?>> StationIdsAsync()
    {
        JsonElement list = await Client.GetFromJsonAsync<JsonElement>("/api/stations", Ct);
        return list.GetProperty("stations").EnumerateArray().Select(station => station.GetProperty("id").GetString());
    }
}
