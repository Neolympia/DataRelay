using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using DataRelay.WebStudio.Hosting;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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

    // On Linux a port DataRelay's account may not open stops the start with
    // the reason, and is not waited for. Risk: a page that never answers, on a
    // port nobody else holds, while the log says that somebody does.
    [Fact]
    public async Task APortTheAccountMayNotOpen_IsNotWaitedFor()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Windows, and root, may open every port.");
        Assert.SkipWhen(File.ReadAllText("/proc/sys/net/ipv4/ip_unprivileged_port_start").Trim() != "1024", "Here every account may open the low ports.");
        var ports = new PatientPorts(Options.Create(new SocketTransportOptions()), NullLoggerFactory.Instance, NullLogger<PatientPorts>.Instance);

        SocketException refused = await Assert.ThrowsAsync<SocketException>(async () => await ports.BindAsync(new IPEndPoint(IPAddress.Loopback, 443), Ct));

        Assert.Equal(SocketError.AccessDenied, refused.SocketErrorCode);
    }

    // Once the page's port is open no other program opens it too, not even on
    // one address alone. Tried with the port open on this computer's address
    // and on every address. Risk: on Windows any account's program answering
    // in the page's place to whoever is at the computer, and taking the
    // password they type.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APortOfThePage_IsNobodyElses(bool everyAddress)
    {
        var ports = new PatientPorts(Options.Create(new SocketTransportOptions()), NullLoggerFactory.Instance, NullLogger<PatientPorts>.Instance);
        await using IConnectionListener page = await ports.BindAsync(new IPEndPoint(everyAddress ? IPAddress.IPv6Any : IPAddress.Loopback, 0), Ct);

        using var other = new TcpListener(IPAddress.Loopback, ((IPEndPoint)page.EndPoint).Port);
        Assert.Throws<SocketException>(other.Start);

        await page.UnbindAsync(Ct);
    }

    // Only the ports DataRelay names are opened, whatever the environment
    // says to the web server it is built on. Tried with an endpoint set as
    // that server reads them. Risk: the page in the clear on a port nobody
    // chose, opened by a variable left there for another program.
    [Fact]
    public async Task AnEndpointInTheEnvironment_OpensNoPort()
    {
        const string Variable = "Kestrel__Endpoints__Stray__Url";
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }

        Environment.SetEnvironmentVariable(Variable, $"http://127.0.0.1:{port}");
        StudioHost host;
        try
        {
            host = await StudioHost.StartAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, null);
        }

        await using (host)
        {
            using var client = new TcpClient();
            await Assert.ThrowsAsync<SocketException>(async () => await client.ConnectAsync(IPAddress.Loopback, port, Ct));
        }
    }

    // A port holds a bounded number of connections and closes those past it,
    // while the local channel still answers. Tried with one connection more
    // than the port holds, each open and saying nothing. Risk: anybody who
    // reaches the page taking, one connection after another, the memory and
    // the sockets of the process the stations run in.
    [Fact]
    public async Task ConnectionsPastTheMostAPortHolds_AreClosed()
    {
        const int Most = 1024;
        await using StudioHost host = await StudioHost.StartAsync();
        Uri page = host.NewClient().BaseAddress!;
        List<TcpClient> open = [];
        try
        {
            for (int i = 0; i <= Most; i++)
            {
                var client = new TcpClient();
                open.Add(client);
                await client.ConnectAsync(IPAddress.Loopback, page.Port, Ct);
            }

            Task<int>[] ends = [.. open.Select(client => client.GetStream().ReadAsync(new byte[1], Ct).AsTask())];
            Task<int> closed = await Task.WhenAny(ends).WaitAsync(TimeSpan.FromSeconds(20), Ct);

            Assert.True(closed.IsFaulted || await closed == 0);
            Assert.Equal(HttpStatusCode.OK, (await host.NewChannelClient().GetAsync("/api/access", Ct)).StatusCode);
        }
        finally
        {
            open.ForEach(client => client.Dispose());
        }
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
