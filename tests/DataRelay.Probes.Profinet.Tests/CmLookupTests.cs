using System.Net;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Probes.Profinet.Tests;

// The lookup at an address, over a real socket: what it gives back, and that
// it ends.
public sealed class CmLookupTests
{
    private static readonly Dictionary<string, string> NoFields = [];

    private static readonly FoundDevice Plc = new("Test", "S7-1500 (BENCH)", "6ES7 516-3AP03-0AB0", "V4.0.0", null, IPAddress.Loopback, null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A device is found by what its entry says, and its entries are asked for
    // to their end, whichever of its ports it answers from. Risk: a PLC that
    // answers from another port missing, or a handle left open in it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task At_FindsTheDevice(bool fromAnotherPort)
    {
        using var mapper = new TestMapper(request => [Proper(request)], fromAnotherPort);

        Assert.Equal([Plc], await Lookup(mapper.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
        Assert.Equal(2, mapper.Requests.Count);
    }

    // What is no answer is dropped and the wait goes on: malformed, empty or
    // oversized datagrams, and an answer to another call. Risk: one stray
    // datagram hiding a PLC.
    [Fact]
    public async Task At_DropsWhatIsNoAnswer()
    {
        using var mapper = new TestMapper(request =>
            [[], new byte[4000], new byte[100], Recorded.Lookup(Guid.NewGuid(), Recorded.SequenceOf(request)), Proper(request)]);

        Assert.Equal([Plc], await Lookup(mapper.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
    }

    // A device that says who it is and then keeps silent is still found.
    // Risk: one lost packet hiding a PLC.
    [Fact]
    public async Task At_KeepsWhatWasSaid()
    {
        using var mapper = new TestMapper(request => Recorded.SequenceOf(request) == 0 ? [Proper(request)] : []);

        Assert.Equal([Plc], await Lookup(mapper.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
    }

    // Entries without an end are read up to a limit. Risk: one hostile host
    // keeping a search from ending.
    [Fact]
    public async Task At_EndsAtTheMostCalls()
    {
        using var mapper = new TestMapper(request => [Recorded.Lookup(Recorded.ActivityOf(request), Recorded.SequenceOf(request))]);

        Assert.Equal([Plc], await Lookup(mapper.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
        Assert.Equal(CmLookup.MostCalls, mapper.Requests.Count);
    }

    // Nothing is found where nothing answers, where nothing listens, where
    // no bridge recognises the device and at an IPv6 address; silence costs
    // less than Wait. Risk: an error that stops the search of the other
    // addresses, or a wait the search takes for a probe that hangs.
    [Fact]
    public async Task At_IsEmpty_WhenNoDeviceIsThere()
    {
        using var silent = new TestMapper(_ => []);
        using var device = new TestMapper(request => [Proper(request)]);
        int closed;
        using (var taken = new TestMapper(_ => []))
        {
            closed = taken.Port;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(await Lookup(silent.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
        Assert.True(clock.Elapsed < Lookup(silent.Port).Wait, $"Took {clock.Elapsed}.");
        Assert.Empty(await Lookup(closed).AtAsync(IPAddress.Loopback, NoFields, Ct));
        Assert.Empty(await new CmLookup([new TestProfinetBridge(0x1234)], device.Port).AtAsync(IPAddress.Loopback, NoFields, Ct));
        Assert.Empty(await Lookup(device.Port).AtAsync(IPAddress.IPv6Loopback, NoFields, Ct));
    }

    // A broadcast address, which the system may refuse to send to, is an
    // address with no device. Risk: a range typed by hand that stops at its
    // last address.
    [Fact]
    public async Task At_ABroadcastAddress_IsEmpty()
    {
        Assert.Empty(await Lookup(9).AtAsync(IPAddress.Broadcast, NoFields, Ct));
    }

    // A search stopped while it waits comes out as a cancellation, at once.
    // Risk: a stop that looks like an address with no device, or that keeps
    // the socket for the whole wait.
    [Fact]
    public async Task At_Stopped_IsACancellation()
    {
        using var asked = new SemaphoreSlim(0);
        using var mapper = new TestMapper(_ =>
        {
            asked.Release();
            return [];
        });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<IReadOnlyList<FoundDevice>> search = Lookup(mapper.Port).AtAsync(IPAddress.Loopback, NoFields, stop.Token);
        await asked.WaitAsync(Ct);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
    }

    // A search already stopped before the lookup begins is a cancellation, for
    // any address, and no request is sent. Tried with an IPv4 address that
    // has a device and an IPv6 one, which a lookup that was not stopped
    // answers with no device. Risk: a stopped search that goes on asking the
    // addresses left, or one that reads as a range with nothing in it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task At_AlreadyStopped_IsACancellation_AndSendsNothing(bool ipV6)
    {
        using var mapper = new TestMapper(request => [Proper(request)]);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Lookup(mapper.Port).AtAsync(ipV6 ? IPAddress.IPv6Loopback : IPAddress.Loopback, NoFields, stopped.Token));

        Assert.Empty(mapper.Requests);
    }

    private static CmLookup Lookup(int port) => new([new TestProfinetBridge(null)], port);

    // The entry, then the end.
    private static byte[] Proper(byte[] request) =>
        Recorded.Lookup(Recorded.ActivityOf(request), Recorded.SequenceOf(request), entry: Recorded.SequenceOf(request) == 0);
}
