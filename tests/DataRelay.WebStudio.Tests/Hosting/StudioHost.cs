using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Stations;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The product started the way Program.cs starts it, in a folder of its own,
// with clients that keep their session cookie like a browser does. Its pieces
// are the test ones (TestCatalog), the protocol's PLCs switched off to its
// sessions and to browsing alike, and its certificates kept in Certificates,
// unless a test brings a catalog of its own.
internal sealed class StudioHost : IAsyncDisposable
{
    public const string AdminName = "Admin";
    public const string AdminPassword = "a long enough secret";

    // Accounts a test adds behind the studio's back, as if by an administrator.
    private static readonly AuditActor By = new(AdminName, AuditActor.Session, "127.0.0.1");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayStudioApp", Guid.NewGuid().ToString("N"));
    private readonly List<HttpClient> _clients = [];
    private readonly Dictionary<HttpClient, CookieContainer> _cookies = [];

    private WebApplication? _app;
    private HttpsCertificate? _https;
    private string _plain = "http://127.0.0.1:";

    public string Data => _root;

    public string Stations => Path.Combine(_root, "stations");

    public string AuditDirectory => Path.Combine(_root, "audit");

    public string Protocols => Path.Combine(_root, "protocols");

    public string Secrets => Path.Combine(_root, "secrets");

    public string Keys => Path.Combine(_root, "keys");

    public LocalChannel Channel => LocalChannel.Of(_root);

    // The PLC certificates of the test protocol, when the test brought no
    // catalog of its own.
    public ParkedCertificates Certificates { get; } = new();

    // DataRelay's own certificate, as the test protocol lists it.
    public static OwnCertificate OwnCertificate { get; } = new(
        new string('B', 40),
        new string('C', 64),
        "CN=DataRelay",
        "RSA",
        DateTimeOffset.UtcNow.AddDays(-1),
        DateTimeOffset.UtcNow.AddYears(1));

    public UserStore Users { get; private set; } = null!;

    public AuditLog Audit { get; private set; } = null!;

    public DataSeal Seal { get; private set; } = null!;

    public string ContentRoot => _app!.Environment.ContentRootPath;

    public ClosedSessions ClosedSessions => _app!.Services.GetRequiredService<ClosedSessions>();

    public T Service<T>()
        where T : notnull => _app!.Services.GetRequiredService<T>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public IReadOnlyCollection<string> Urls => [.. _app!.Urls];

    // With https, the network side listens too, on loopback with a
    // certificate of its own, which NewHttpsClient() trusts.
    // Without web, as with --no-web, only the local channel listens. The
    // probes join the catalog when the test brought none of its own. With
    // ipv6Loopback the plain port and the network side listen on ::1 instead
    // of 127.0.0.1.
    public static async Task<StudioHost> StartAsync(Func<string, Task>? prepareStations = null, TrustedProxies? proxies = null, HttpsEndpoint? network = null, bool https = false, bool fullKeyCopyCost = false, bool fullSnapshotCost = false, IDataKeyKeeper? keeper = null, SlotKeeper? slotKeeper = null, bool keyPagesOnNetwork = false, PieceCatalog? catalog = null, bool web = true, IReadOnlyList<IDeviceProbe>? probes = null, bool ipv6Loopback = false, int port = 0)
    {
        var host = new StudioHost();
        if (ipv6Loopback)
        {
            host._plain = "http://[::1]:";
        }

        PrivateFolder.Create(host.Stations);
        if (prepareStations is not null)
        {
            await prepareStations(host.Stations);
            host.SealPlainStations();
        }

        // Wrapped as the program wraps the system's keeper, whichever a test brings.
        SlotKeeper slots = slotKeeper ?? new SlotKeeper(keeper ?? new PlainKeyKeeper());
        DataSeal seal = StudioSeal.Of(host.Stations, host.Secrets, host.Data, slots);
        if (https)
        {
            host._https = new HttpsCertificate(
                SelfSignedCertificate.GetOrCreate(Path.Combine(host._root, "https", "certificate.pfx"), SelfSignedCertificate.Names.OfThisMachine(), seal.PasswordFor(SelfSignedCertificate.KeyPasswordUse)!, TimeProvider.System).Certificate,
                provided: false,
                created: true);
            network = new HttpsEndpoint(new NetworkListening(new IPEndPoint(ipv6Loopback ? IPAddress.IPv6Loopback : IPAddress.Loopback, 0)), host._https);
        }

        var switchedOff = new PlcUnreachable("Switched off.");
        var offPlcs = new StandInBrowser(_ => false, switchedOff, switchedOff);
        catalog ??= TestCatalog.With(protocol => new TestRunningProtocol(
            protocol,
            new UnreachablePlc(),
            host.Certificates,
            new KeptOwnCertificates(OwnCertificate),
            offPlcs,
            offPlcs), probes: probes);
        EngineStartup startup = await EnginePreparation.PrepareAsync(host.Stations, NullLoggerFactory.Instance, host.Protocols, host.Secrets, seal, catalog, Ct);
        host.Seal = seal;
        host.Audit = new AuditLog(host.AuditDirectory, seal, TimeProvider.System);
        host.Users = await UserStore.OpenAsync(AccessSetup.FolderIn(host.Data, seal), host.Audit, CheapHashing.Iterations, Ct);
        var files = new PasswordFiles(
            fullKeyCopyCost ? PasswordFiles.FullCost.KeyCopy : CheapHashing.ForKeyCopy,
            fullSnapshotCost ? PasswordFiles.FullCost.Snapshot : CheapHashing.Snapshot,
            CheapHashing.KeySlots);
        host._app = StudioApp.BuildWeb(startup, host.Users, host.Audit, host._root, seal.PasswordFor(SelfSignedCertificate.KeyPasswordUse)!, new Listening(host.Channel, web ? host._plain + port.ToString(CultureInfo.InvariantCulture) : null, network), host.Protocols, slots, files, proxies, keyPagesOnNetwork);
        await host._app.StartAsync(Ct);
        return host;
    }

    // A station written to the folder as plain JSON by a test, as the
    // studio keeps it: encrypted under the key the engine reads. Nothing is
    // validated, so a broken file stays broken.
    public void SealStation(string id, string json)
    {
        SealedFolder folder = StationFile.SealedIn(Stations, new DataSeal(Secrets, new PlainKeyKeeper(), Stations));
        folder.Write(id, Encoding.UTF8.GetBytes(json));
    }

    // The stamp of a station's saved file, as a comparison gives it.
    public async Task<string> StampOfAsync(string id) =>
        (await Service<StationOverview>().CompareAsync(id, Ct))?.Stamp ?? throw new InvalidOperationException($"{id} has no saved file.");

    // Every *.json a test left in the stations folder becomes the sealed file
    // of the same name, and what was applied from it: the studio starts with
    // these stations at work, as after a restart.
    private void SealPlainStations()
    {
        foreach (string file in Directory.GetFiles(Stations, "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(file);
            string json = File.ReadAllText(file);
            SealStation(id, json);
            StationFile.OnlineSealedIn(Stations, new DataSeal(Secrets, new PlainKeyKeeper(), Stations)).Write(id, Encoding.UTF8.GetBytes(json));
            File.Delete(file);
        }
    }

    // A client on the local channel, as the terminal's commands reach the
    // studio.
    public HttpClient NewChannelClient()
    {
        HttpClient client = ChannelClient.For(Channel);
        _clients.Add(client);
        return client;
    }

    // A client as the studio's page calls: with its header on every request.
    public HttpClient NewClient()
    {
        var cookies = new CookieContainer();
        HttpClient client = Kept(Browser(cookies));
        _cookies.Add(client, cookies);
        return client;
    }

    // A page of another site, or of another port of this host, open in the
    // same browser as a client NewClient made: it is sent the same cookies,
    // but can neither add the studio's header nor read the session's proof.
    public HttpClient ForeignPageOf(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        HttpClient foreign = Browser(_cookies[client]);
        _clients.Add(foreign);
        return foreign;
    }

    private HttpClient Browser(CookieContainer cookies) => Plain(handler => handler.CookieContainer = cookies);

    // A client of the plain HTTP port, its handler set up by the caller.
    private HttpClient Plain(Action<HttpClientHandler> setUp)
    {
#pragma warning disable CA2000 // The client disposes its handlers, and the host disposes the client
        var handler = new HttpClientHandler { CheckCertificateRevocationList = true };
        setUp(handler);
        return new HttpClient(handler.UseCookies ? new SessionProofHandler(handler) : handler) { BaseAddress = new Uri(_app!.Urls.Single(url => url.StartsWith(_plain, StringComparison.Ordinal))) };
#pragma warning restore CA2000
    }

    // A service account with one key, made by the administrator signed in on
    // admin; the answer holds the key, shown this once, and its id.
    public static async Task<JsonElement> NewServiceKeyAsync(HttpClient admin, string service, string? role = null, string[]? grants = null)
    {
        await PostAsync(admin, "/api/users/services", new { name = service, role, grants });
        HttpResponseMessage response = await PostAsync(admin, $"/api/users/{service}/keys", new { label = "test key" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    // A client that calls with the key NewServiceKeyAsync made.
    public HttpClient WithKey(JsonElement created)
    {
        HttpClient client = NewClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.GetProperty("key").GetString());
        return client;
    }

    // A client on the network side, trusting exactly the certificate the
    // test gave the studio and nothing else, as a person comparing the
    // fingerprint would.
    public HttpClient NewHttpsClient(string expectedThumbprint)
    {
#pragma warning disable CA2000 // The client disposes its handlers, and the host disposes the client
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.Thumbprint == expectedThumbprint
        };
        return Kept(new HttpClient(new SessionProofHandler(handler)) { BaseAddress = new Uri(_app!.Urls.Single(url => url.StartsWith("https:", StringComparison.Ordinal))) });
#pragma warning restore CA2000
    }

    public HttpClient NewHttpsClient() => NewHttpsClient(_https!.Certificate.Thumbprint);

    // A client signed in as the first account, created the way a fresh
    // installation creates it, or over the local channel where the test put
    // stations there first: the page makes none then.
    public async Task<HttpClient> AdminAsync()
    {
        HttpClient client = NewClient();
        var account = new { name = AdminName, password = AdminPassword };
        if (Service<SetupGate>().AccountsMissing)
        {
            HttpResponseMessage made = await PostAsync(NewChannelClient(), "/api/access/setup", account);
            Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync(Ct));
        }

        HttpResponseMessage response = await PostAsync(client, Users.IsEmpty ? "/api/access/setup" : "/api/access/sign-in", account);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return client;
    }

    // A client that keeps no cookies: whatever cookie a request carries, the
    // test wrote it there.
    public HttpClient NewCookielessClient() => Kept(Plain(handler => handler.UseCookies = false));

    // A client of the test's, disposed with the host, sending the studio's
    // header as its page does.
    private HttpClient Kept(HttpClient client)
    {
        client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        _clients.Add(client);
        return client;
    }

    // The session of a sign-in, held by the test.
    public async Task<SessionCopy> SessionCopyAsync(string name, string password)
    {
        HttpResponseMessage response = await PostAsync(NewCookielessClient(), "/api/access/sign-in", new { name, password });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return SessionCopy.Of(response);
    }

    // An account added by the first one, an owner, which is made here the
    // way a fresh installation makes it when there is none yet.
    public async Task<HttpClient> SignedInAsync(string name, string password, Role role, params Grant[] grants)
    {
        if (Users.IsEmpty)
        {
            await Users.AddFirstAsync(AdminName, AdminPassword, By, Ct);
        }

        await Users.AddAsync(name, password, role, grants, By, Ct);
        HttpClient client = NewClient();
        HttpResponseMessage response = await PostAsync(client, "/api/access/sign-in", new { name, password });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return client;
    }

    // The headers a reverse proxy adds, each only when given.
    public static void Forward(HttpRequestMessage request, string? forwardedFor, string? forwardedProto)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        if (forwardedProto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        }
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? body = null, string? forwardedFor = null, string? forwardedProto = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = body is null ? null : JsonContent.Create(body)
        };
        Forward(request, forwardedFor, forwardedProto);
        return await client.SendAsync(request, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (HttpClient client in _clients)
        {
            client.Dispose();
        }

        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _https?.Dispose();
        Users?.Dispose();
        Audit?.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
