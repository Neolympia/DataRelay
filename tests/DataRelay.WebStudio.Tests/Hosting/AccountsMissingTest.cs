using System.Net;
using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A data folder that holds a station and no account, as one is left when the
// accounts' file is taken away.
public sealed class AccountsMissingTest : IAsyncLifetime
{
    private StudioHost? _host;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        _host = await StudioHost.StartAsync(stations => File.WriteAllTextAsync(Path.Combine(stations, "line1.json"), DataRelay.Contracts.StationConfigJson.Serialize(TestStation.Config()), Ct));

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // With stations and no accounts, the page makes no first account and
    // restores nothing, on this computer either: it is refused with a code of
    // its own, no one-time code exists, and who asks is told the accounts are
    // missing before typing anything. Risk: whoever sits at the computer, and on
    // Windows reads the log DataRelay writes there as anybody may, made owner of
    // a plant whose accounts' file went missing.
    [Fact]
    public async Task OnThisComputer_ThePageMakesNoAccount()
    {
        HttpClient client = Host.NewClient();
        var account = new { name = StudioHost.AdminName, password = StudioHost.AdminPassword, code = (string?)null };

        HttpResponseMessage without = await StudioHost.PostAsync(client, "/api/access/setup", account);
        HttpResponseMessage restore = await StudioHost.PostAsync(client, "/api/first-start/restore", new { });
        string who = await client.GetStringAsync("/api/access", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, without.StatusCode);
        Assert.Contains("access.setupAccountsMissing", await without.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, restore.StatusCode);
        Assert.Null(Host.Service<SetupGate>().Code);
        Assert.Contains("\"accountsMissing\":true", who, StringComparison.Ordinal);
    }

    // The local channel makes the first account even then: only the account
    // DataRelay runs as and the system's administrators open it. Risk: a plant
    // whose accounts went missing with no way back in.
    [Fact]
    public async Task OnTheLocalChannel_TheFirstAccountIsMade()
    {
        HttpResponseMessage made = await StudioHost.PostAsync(Host.NewChannelClient(), "/api/access/setup", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
    }
}
