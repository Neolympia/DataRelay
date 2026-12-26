using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class PatientPortsTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // With another program on the page's port DataRelay starts all the same,
    // answering on its local channel, and its page answers on the port soon
    // after that program lets it go, with no restart. Risk: any account of
    // the computer that opens the port first keeping every station of the
    // plant stopped.
    [Fact]
    public async Task APortSomebodyElseHolds_StopsNoStation_AndIsTakenOnceFree()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        await using StudioHost host = await StudioHost.StartAsync(port: ((IPEndPoint)other.LocalEndpoint).Port);

        JsonElement onChannel = await host.NewChannelClient().GetFromJsonAsync<JsonElement>("/api/access", Ct);
        other.Stop();

        Assert.True(onChannel.GetProperty("setupRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await PageAsync(host));
    }

    // A stop that comes while the port is still held ends at once. Risk: a
    // service that never stops, killed by the system while its stations run.
    [Fact]
    public async Task AStopWhileThePortIsHeld_Ends()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        StudioHost host = await StudioHost.StartAsync(port: ((IPEndPoint)other.LocalEndpoint).Port);

        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    private static async Task<HttpStatusCode> PageAsync(StudioHost host)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        enough.CancelAfter(TimeSpan.FromSeconds(30));
        HttpClient client = host.NewClient();
        while (true)
        {
            try
            {
                return (await client.GetAsync("/api/access", enough.Token)).StatusCode;
            }
            catch (HttpRequestException)
            {
                await Task.Delay(100, enough.Token);
            }
        }
    }
}
