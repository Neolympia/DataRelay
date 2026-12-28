using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Probes.Profinet.Tests;

// The PROFINET probe on a cable: what it gives back, read through its
// bridges.
public sealed class RunningProfinetTests
{
    private const ushort Siemens = 0x002A;

    // The answers are there at once, but on a computer busy with the whole
    // check the first of them alone can take most of a second to read.
    private static readonly TimeSpan Listen = TimeSpan.FromSeconds(5);

    private static readonly Dictionary<string, string> NoFields = [];

    private static readonly FoundDevice Cpu = new(
        "Test", "S7-1500", null, null, "plcxb1.profinetxainterfacexb1036c", IPAddress.Parse("10.0.5.12"), PhysicalAddress.Parse("AC6417000083"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A device that answers is found once, however often it answers and
    // whatever else is on the cable; the network is closed when the time to
    // answer is over, within the probe's Wait. Risk: two tiles for one PLC,
    // a stray frame ending the search, or a network left open.
    [Fact]
    public async Task On_GivesEachRecognisedDeviceOnce()
    {
        using var frames = new TestFrames(request => [[], new byte[60], Recorded.Answer(Recorded.IdOf(request)), Recorded.Answer(Recorded.IdOf(request))]);

        RunningProfinet running = Running(frames, Siemens);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal([Cpu], (await running.OnAsync(Recorded.Link, NoFields, Ct)).Devices);
        Assert.True(clock.Elapsed < running.Wait, $"Took {clock.Elapsed}.");
        Assert.True(frames.Disposed);
    }

    // What no bridge recognises is left out, and the answer to an earlier
    // request is no answer. Risk: a switch shown as a PLC, or a device that
    // is gone.
    [Theory]
    [InlineData(0x1234, true)]
    [InlineData(Siemens, false)]
    public async Task On_LeavesOutTheRest(int vendor, bool thisRequest)
    {
        using var frames = new TestFrames(request => [Recorded.Answer(thisRequest ? Recorded.IdOf(request) : ~Recorded.IdOf(request))]);

        Assert.Empty((await Running(frames, (ushort)vendor).OnAsync(Recorded.Link, NoFields, Ct)).Devices);
    }

    // A network that goes down meanwhile keeps what had answered, and one
    // that cannot be opened gives nothing. Risk: one network unplugged
    // stopping the search of the others.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task On_ANetworkThatFails_KeepsWhatAnswered(bool opens, int found)
    {
        using var frames = new TestFrames(request => [Recorded.Answer(Recorded.IdOf(request))], fails: true, opens);

        Assert.Equal(found, (await Running(frames, Siemens).OnAsync(Recorded.Link, NoFields, Ct)).Devices.Count);
    }

    // Past the most devices a network holds the search ends, whatever goes
    // on answering, and says it may have left some out. Risk: one hostile host
    // filling the memory with made up devices, or keeping the PLCs out of the
    // list with nobody told.
    [Fact]
    public async Task On_StopsAtTheMostDevices()
    {
        using var frames = new TestFrames(request => Endless(Recorded.IdOf(request)));

        HeardDevices found = await new RunningProfinet(new ProfinetProbe(), [new TestProfinetBridge(Siemens)], frames, Timeout.InfiniteTimeSpan)
            .OnAsync(Recorded.Link, NoFields, Ct);

        Assert.Equal(RunningProfinet.MostDevices, found.Devices.Count);
        Assert.True(found.LeftOut);
    }

    // What no bridge recognises does not count towards the most: a PLC that
    // answers after more of it than a network holds is still found. Risk: one
    // hostile host answering under made up MACs, faster than the PLCs, and the
    // search ending with none of them and nothing said.
    [Fact]
    public async Task On_WhatIsNotRecognised_DoesNotEndTheSearch()
    {
        using var frames = new TestFrames(request =>
        [
            .. Endless(Recorded.IdOf(request)).Take(RunningProfinet.MostDevices + 1).Select(OfAnotherMaker),
            Recorded.Answer(Recorded.IdOf(request)),
        ]);

        HeardDevices found = await Running(frames, Siemens).OnAsync(Recorded.Link, NoFields, Ct);

        Assert.Equal([Cpu], found.Devices);
        Assert.False(found.LeftOut);
    }

    // A search stopped halfway comes out as a cancellation, at once, and
    // closes the network. Risk: a stop that looks like an empty search, or
    // leaves the network open.
    [Fact]
    public async Task On_Stopped_ClosesTheNetwork()
    {
        using var frames = new TestFrames(_ => []);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<HeardDevices> search = new RunningProfinet(new ProfinetProbe(), [], frames, Timeout.InfiniteTimeSpan)
            .OnAsync(Recorded.Link, NoFields, stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
        Assert.True(frames.Disposed);
    }

    // A search already stopped before it begins is a cancellation and opens
    // no network: nothing is sent, and no channel is made to be closed again.
    // Risk: a stopped search that still opens the cable and sends an Identify
    // on it, on every network left of the list.
    [Fact]
    public async Task On_AlreadyStopped_IsACancellation_AndOpensNoNetwork()
    {
        bool sent = false;
        using var frames = new TestFrames(_ =>
        {
            sent = true;
            return [];
        });
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Running(frames, Siemens).OnAsync(Recorded.Link, NoFields, stopped.Token));

        Assert.False(sent);
        Assert.False(frames.Disposed);
    }

    // A network that fails as the search is stopped is a stop. Risk: a
    // stopped search shown as one that ended with what it had.
    [Fact]
    public async Task On_StoppedAsTheNetworkFails_IsAStop()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var frames = new TestFrames(_ => Stopping(stop), fails: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Running(frames, Siemens).OnAsync(Recorded.Link, NoFields, stop.Token));
    }

    // On a network with no Ethernet address, a tunnel for one, nothing is
    // sent and no device is given. Risk: a frame with no sender on a VPN.
    [Fact]
    public async Task On_ANetworkWithNoMac_GivesNothing()
    {
        bool sent = false;
        using var frames = new TestFrames(_ =>
        {
            sent = true;
            return [];
        });

        Assert.Empty((await Running(frames, Siemens).OnAsync(Recorded.Link with { Own = PhysicalAddress.None }, NoFields, Ct)).Devices);
        Assert.False(sent);
    }

    // The probe listens on cables and asks addresses, is started only with
    // bridges that read PROFINET, and on this computer says nothing keeps it
    // or one of the obstacles it lists. Risk: a bridge of another probe
    // failing at the first device, or an obstacle with no text on the page.
    [Fact]
    public void Start_TakesProfinetBridgesAlone()
    {
        var probe = new ProfinetProbe();
        IRunningProbe running = probe.Start(new ProbeStart([new TestProfinetBridge(Siemens)], NullLoggerFactory.Instance));

        Assert.NotNull(running.Addresses);
        Assert.True(running.Links!.Obstacle() is not { } obstacle || probe.Obstacles.Contains(obstacle));
        Assert.Throws<ArgumentException>(() => probe.Start(new ProbeStart([new OtherBridge()], NullLoggerFactory.Instance)));
    }

    // A network this computer does not have opens on none of the systems'
    // real ways to its frames, and gives no device instead of an error.
    // Risk: an adapter unplugged between listing and searching stopping the
    // search.
    [Fact]
    public async Task On_ANetworkThatIsGone_GivesNothing()
    {
        IRunningProbe running = new ProfinetProbe().Start(new ProbeStart([], NullLoggerFactory.Instance));

        Assert.Empty((await running.Links!.OnAsync(Recorded.Link, NoFields, Ct)).Devices);
    }

    private static RunningProfinet Running(TestFrames frames, ushort vendor) =>
        new(new ProfinetProbe(), [new TestProfinetBridge(vendor)], frames, Listen);

    // No answer, the search stopped while it is asked for.
    private static IEnumerable<byte[]> Stopping(CancellationTokenSource stop)
    {
        stop.Cancel();
        yield break;
    }

    // Answers from a new MAC each, without end.
    private static IEnumerable<byte[]> Endless(uint id)
    {
        for (int i = 0; ; i++)
        {
            byte[] frame = Recorded.Answer(id);
            BitConverter.TryWriteBytes(frame.AsSpan(6), i);
            yield return frame;
        }
    }

    private static byte[] OfAnotherMaker(byte[] answer)
    {
        // The block of the device's ids: its option and suboption, its length
        // and its two bytes of info, then the vendor.
        int ids = answer.AsSpan().IndexOf<byte>([0x02, 0x03, 0x00, 0x06]);
        answer[ids + 7] ^= 0xFF;
        return answer;
    }

    private sealed class OtherBridge : IProbeBridge
    {
        public string Probe => ProfinetProbe.ProbeName;

        public string Controller => "Test";
    }
}
