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

    // With stations and no accounts, the page on this computer makes the
    // first account, or restores a snapshot, only with the code from the log,
    // refused otherwise with a code of its own. Risk: whoever sits at the
    // computer and got rid of the accounts' file made owner of a plant.
    [Fact]
    public async Task OnThisComputer_TheFirstAccountNeedsTheCode()
    {
        HttpClient client = Host.NewClient();
        var account = new { name = StudioHost.AdminName, password = StudioHost.AdminPassword, code = (string?)null };

        HttpResponseMessage without = await StudioHost.PostAsync(client, "/api/access/setup", account);
        HttpResponseMessage restore = await StudioHost.PostAsync(client, "/api/first-start/restore", new { });
        HttpResponseMessage with = await StudioHost.PostAsync(client, "/api/access/setup", account with { code = Host.Service<SetupGate>().Code });

        Assert.Equal(HttpStatusCode.Forbidden, without.StatusCode);
        Assert.Contains("access.setupAccountsMissing", await without.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, restore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
    }

    // The local channel asks for no code even then: only the account
    // DataRelay runs as and the system's administrators open it, who read the
    // log anyway. Risk: the computer's administrator kept out of a plant
    // whose log they cannot find.
    [Fact]
    public async Task OnTheLocalChannel_TheFirstAccountNeedsNoCode()
    {
        HttpResponseMessage made = await StudioHost.PostAsync(Host.NewChannelClient(), "/api/access/setup", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
    }
}
