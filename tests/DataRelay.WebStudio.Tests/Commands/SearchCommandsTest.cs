using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Tests.Search;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// DataRelay stations search, against the real studio over its local channel.
public sealed class SearchCommandsTest
{
    private static readonly string[] Search = ["stations", "search", "--range", "10.9.0.1-10.9.3.255", "--account", SearchStudio.Integrator];
    private static readonly string[] Stop = ["stations", "search", "stop", "--account", SearchStudio.Integrator];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The command waits for the search and writes what it found; one another
    // person stopped did not go through everything, and the exit code says
    // so. A device is written with every address it has. What a probe asks is
    // asked without echo and reaches it. Risk: a script that takes half a
    // search for the plant's every device, a second address of a PLC that
    // passes for another PLC's, or a password among the arguments.
    [Fact]
    public async Task ASearch_IsWaitedFor_AndOneCutShortSaysSo()
    {
        TestAddresses addresses = SearchStudio.Addresses("203.0.113.10");
        (StudioHost host, _) = await SearchStudio.StartAsync(addresses);
        await using StudioHost running = host;

        Task<Run> searching = RunAsync(host, [.. Search, "--ask", "test.community"], SearchStudio.Password, "plant-secret");
        await Eventually.TrueAsync(() => addresses.Asked.Count > 0);
        Run joined = await RunAsync(host, Stop, SearchStudio.Password);
        Run searched = await searching;
        Run shown = await RunAsync(host, ["stations", "search", "show", "--account", SearchStudio.Integrator], SearchStudio.Password);

        Assert.Equal((ExitCode.Done, ExitCode.Fault, ExitCode.Done), (joined.Exit, searched.Exit, shown.Exit));
        Assert.Contains("Stopped", searched.Error, StringComparison.Ordinal);
        Assert.Contains($"Test  CPU 1  6ES7  V1  press  {SearchStudio.DeviceAddress}  02:00:00:00:00:AB  OutsideNetworks  also at 203.0.113.10", searched.Out, StringComparison.Ordinal);
        Assert.Contains("Link  test  Not on this computer.", searched.Out, StringComparison.Ordinal);
        Assert.Contains("Range  10.9.0.1 - 10.9.3.255", searched.Out, StringComparison.Ordinal);
        Assert.Equal(searched.Out, shown.Out);
        Assert.Equal("plant-secret", addresses.Fields!["community"]);
        Assert.DoesNotContain("plant-secret", searched.Out + searched.Error, StringComparison.Ordinal);
    }

    // Ctrl+C stops the search the command began, and leaves alone one that
    // was already running, which is another person's. Risk: a search nobody
    // watches left going over the plant, or another person's cut short.
    [Fact]
    public async Task CtrlC_StopsOnlyTheSearchTheCommandBegan()
    {
        TestAddresses addresses = SearchStudio.Addresses();
        (StudioHost host, HttpClient client) = await SearchStudio.StartAsync(addresses);
        await using StudioHost running = host;

        Run began = await InterruptedAsync(host);
        Assert.Equal(ExitCode.Interrupted, began.Exit);
        Assert.Contains("\"state\":\"Stopped\"", await client.GetStringAsync("/api/search", Ct), StringComparison.Ordinal);

        await StudioHost.PostAsync(client, "/api/search", new { ranges = new[] { new { first = "10.9.0.1", last = "10.9.3.255" } } });
        Run joined = await InterruptedAsync(host);
        Assert.Equal(ExitCode.Interrupted, joined.Exit);
        Assert.Contains("already running", joined.Error, StringComparison.Ordinal);
        Assert.Contains("\"state\":\"Running\"", await client.GetStringAsync("/api/search", Ct), StringComparison.Ordinal);
    }

    // Interrupted while it waits: seconds after it signed in, since it reads
    // the search again every second until its end.
    private static async Task<Run> InterruptedAsync(StudioHost host)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        return await RunAsync(host.Channel.Address, Search, _ =>
        {
            cancel.CancelAfter(TimeSpan.FromSeconds(4));
            return new Secret(SearchStudio.Password);
        }, cancel.Token);
    }

    // What is no range, or names no probe's field, is refused before
    // anything is asked of the person.
    [Theory]
    [InlineData("--range", "10.0.0.1-10.0.0.2-10.0.0.3")]
    [InlineData("--ask", "community")]
    public async Task WhatDoesNotRead_IsRefusedBeforeSigningIn(string option, string value)
    {
        (StudioHost host, _) = await SearchStudio.StartAsync(SearchStudio.Addresses());
        await using StudioHost running = host;

        Run refused = await RunAsync(host, ["stations", "search", option, value, "--account", SearchStudio.Integrator], SearchStudio.Password);

        Assert.Equal((ExitCode.Refused, 0), (refused.Exit, refused.Asked));
        Assert.Contains(value, refused.Error, StringComparison.Ordinal);
    }
}
