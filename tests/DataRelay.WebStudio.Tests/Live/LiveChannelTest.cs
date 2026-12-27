using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace DataRelay.WebStudio.Tests.Live;

// The live channel stays open for as long as a dashboard does, which on a
// panel can be days. Taking access away has to reach it too, not only the
// next ordinary request.
public sealed class LiveChannelTest : IAsyncLifetime
{
    private static readonly AuditActor By = new("Admin", AuditActor.Session, "127.0.0.1");

    private StudioHost? _host;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync();
        await _host.AdminAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // A dashboard's live channel lasts as long as the page, days on a panel;
    // revoking the key it was opened with closes it within a tick, as it ends
    // every other request.
    [Fact]
    public async Task ARevokedKey_ClosesItsLiveChannel()
    {
        (string key, ApiKey record) = await NewKeyAsync("Mes");
        await using HubConnection channel = await OpenAsync(key);
        Task closed = ClosedAsync(channel);

        await Host.Users.RevokeKeyAsync("Mes", record.Id, By, Ct);

        await closed.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    // Taking away the right to see the plant's state closes a live channel
    // already open, not only the next request.
    [Fact]
    public async Task LosingTheRightToSeeTheState_ClosesTheLiveChannel()
    {
        (string key, _) = await NewKeyAsync("Mes", Role.Administrator);
        await using HubConnection channel = await OpenAsync(key);
        Task closed = ClosedAsync(channel);

        await Host.Users.SetAccessAsync("Mes", Role.Auditor, [], By, Ct);

        await closed.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    // The check on open channels closes only those whose access no longer
    // stands: a channel whose key still holds stays open, second after
    // second.
    [Fact]
    public async Task AChannelWhoseAccessStands_StaysOpen()
    {
        (string key, _) = await NewKeyAsync("Mes");
        await using HubConnection channel = await OpenAsync(key);
        Task closed = ClosedAsync(channel);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.False(closed.IsCompleted);
        Assert.Equal(HubConnectionState.Connected, channel.State);
    }

    // A browser opens the channel with its session cookie; the channel must
    // stay open while the session stands and close once it does not.
    [Fact]
    public async Task ASessionsChannel_StaysOpen_UntilThePasswordChanges()
    {
        (System.Net.CookieContainer cookies, string proof) = await MarioSignedInAsync();

        await using HubConnection channel = await OpenAsync(options =>
        {
            options.Cookies = cookies;
            options.Headers[StudioRequestsOnly.Header] = "1";
            options.Headers[SessionProof.Header] = proof;
        });
        Task closed = ClosedAsync(channel);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(closed.IsCompleted, "A standing session's channel was closed.");

        await Host.Users.SetPasswordAsync("Mario", "another long secret", By, Ct);

        await closed.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    // With a session cookie, the live channel opens only through a
    // negotiation carrying the studio's header: a negotiation without it, and
    // a WebSocket opened straight away with no negotiated token, are refused,
    // while the same session with the header opens. A slash after the
    // negotiation's address changes nothing. A page of another site,
    // or of another port of this host, which gets the cookie as the same
    // site, would otherwise read the plant's state through its own socket.
    [Fact]
    public async Task ASessionsChannel_OpensOnlyThroughANegotiationWithTheHeader()
    {
        (System.Net.CookieContainer cookies, string proof) = await MarioSignedInAsync();
        HttpClient client = Host.NewClient();

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => OpenAsync(options => options.Cookies = cookies));

        using var slashed = new HttpRequestMessage(HttpMethod.Post, "/hub/live/negotiate/?negotiateVersion=1&id=1");
        slashed.Headers.Add("Cookie", cookies.GetCookieHeader(client.BaseAddress!));
        slashed.Headers.Add(SessionProof.Header, proof);
        using var elsewhere = new HttpClient { BaseAddress = client.BaseAddress };
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await elsewhere.SendAsync(slashed, Ct)).StatusCode);

        using var socket = new System.Net.WebSockets.ClientWebSocket();
        socket.Options.Cookies = cookies;
        var address = new UriBuilder(new Uri(client.BaseAddress!, "/hub/live")) { Scheme = "ws" };
        await Assert.ThrowsAsync<System.Net.WebSockets.WebSocketException>(() => socket.ConnectAsync(address.Uri, Ct));

        await using HubConnection channel = await OpenAsync(options =>
        {
            options.Cookies = cookies;
            options.Headers[StudioRequestsOnly.Header] = "1";
            options.Headers[SessionProof.Header] = proof;
        });
        Assert.Equal(HubConnectionState.Connected, channel.State);
    }

    // A key's channel opens when its negotiation and its WebSocket come
    // seconds apart: each request with the key is signed in anew, and the two
    // must still count as one user. Tried with more than a second between
    // them, so the moment each was signed in differs. Risk: a dashboard
    // refused at random, more often the busier the studio is.
    [Fact]
    public async Task AKeysChannel_Opens_WhenItsWebSocketComesASecondAfterTheNegotiation()
    {
        (string key, _) = await NewKeyAsync("Mes");
        HttpClient client = Host.NewClient();
        using var negotiate = new HttpRequestMessage(HttpMethod.Post, "/hub/live/negotiate?negotiateVersion=1");
        negotiate.Headers.Add("Authorization", "Bearer " + key);
        using HttpResponseMessage negotiated = await client.SendAsync(negotiate, Ct);
        negotiated.EnsureSuccessStatusCode();
        using System.Text.Json.JsonDocument body = System.Text.Json.JsonDocument.Parse(await negotiated.Content.ReadAsStringAsync(Ct));
        string token = body.RootElement.GetProperty("connectionToken").GetString()!;

        await Task.Delay(TimeSpan.FromSeconds(1.1), Ct);

        using var socket = new System.Net.WebSockets.ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        var address = new UriBuilder(new Uri(client.BaseAddress!, "/hub/live")) { Scheme = "ws", Query = "id=" + token };
        await socket.ConnectAsync(address.Uri, Ct);
        Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);
    }

    private async Task<(string Key, ApiKey Record)> NewKeyAsync(string name, Role role = Role.Observer)
    {
        await Host.Users.AddServiceAsync(name, role, [], By, Ct);
        return await Host.Users.CreateKeyAsync(name, "test", By, Ct);
    }

    private Task<HubConnection> OpenAsync(string key)
    {
        return OpenAsync(options => options.Headers["Authorization"] = "Bearer " + key);
    }

    private async Task<HubConnection> OpenAsync(Action<HttpConnectionOptions> signIn)
    {
        HubConnection channel = new HubConnectionBuilder()
            .WithUrl(new Uri(Host.NewClient().BaseAddress!, "/hub/live"), HttpTransportType.WebSockets, signIn)
            .Build();
        await channel.StartAsync(Ct);
        return channel;
    }

    private static Task ClosedAsync(HubConnection channel)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        return closed.Task;
    }

    // Mario, an observer, signed in as a browser does: the cookies it keeps,
    // and the proof its page does.
    private async Task<(System.Net.CookieContainer Cookies, string Proof)> MarioSignedInAsync()
    {
        await Host.Users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);
        var cookies = new System.Net.CookieContainer();
        using var handler = new HttpClientHandler { CookieContainer = cookies, CheckCertificateRevocationList = true };
        using var browser = new HttpClient(handler) { BaseAddress = Host.NewClient().BaseAddress };
        browser.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        HttpResponseMessage signedIn = await StudioHost.PostAsync(browser, "/api/access/sign-in", new { name = "Mario", password = "a long enough secret" });
        Assert.True(signedIn.IsSuccessStatusCode);
        return (cookies, SessionCopy.Of(signedIn).Proof);
    }
}
