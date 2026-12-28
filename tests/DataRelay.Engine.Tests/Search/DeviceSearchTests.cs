using System.Net;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using Xunit;
using static DataRelay.Engine.Tests.Search.SearchBench;

namespace DataRelay.Engine.Tests.Search;

public sealed class DeviceSearchTests
{
    private const string A = "020000000001";
    private const string B = "020000000002";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Every address of the networks and the ranges is asked once through
    // each probe, every source counts its own, and what was asked last is
    // said only while the search runs.
    [Fact]
    public async Task EveryAddress_IsAskedOnceThroughEachProbe()
    {
        var one = new TestAddresses(Device("10.0.0.2", A));
        var two = new TestAddresses();
        await using var bench = new SearchBench([new TestProbe("one", one), new TestProbe("two", two)], networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync(Range("10.9.0.1", "10.9.0.3"));

        Assert.Equal(8, one.Asked.Distinct().Count());
        Assert.Equal((8, 8), (one.Asked.Count, two.Asked.Count));
        Assert.Equal((SearchState.Finished, (SearchAttempt?)null), (status.State, status.Trying));
        Assert.Equal(
            [
                new SearchSource(SearchSourceKind.Network, "10.0.0.0/29", "eth0", 5, 5, 1, null),
                new SearchSource(SearchSourceKind.Range, "10.9.0.1 - 10.9.0.3", null, 3, 3, 0, null),
                new SearchSource(SearchSourceKind.Neighbours, "", null, 0, 0, 0, null),
            ],
            status.Sources);
    }

    // What a person typed reaches the probe it was typed for and no other.
    // Risk: a password of reading sent through the wrong probe.
    [Fact]
    public async Task WhatIsTypedForAProbe_ReachesThatOne()
    {
        var one = new TestAddresses();
        var two = new TestAddresses();
        await using var bench = new SearchBench([new TestProbe("one", one), new TestProbe("two", two)]);

        await bench.BeginAsync(Request(Range("10.0.0.1", "10.0.0.1")) with
        {
            Fields = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["one"] = new Dictionary<string, string> { ["community"] = "plant" } }
        });
        await bench.EndedAsync();

        Assert.Equal("plant", Assert.Single(one.Fields!).Value);
        Assert.Empty(two.Fields!);
    }

    // What a person typed is let go when the search ends, though its results
    // are kept. Risk: a password of reading left in memory for as long.
    [Fact]
    public async Task WhatIsTyped_IsLetGoWhenTheSearchEnds()
    {
        await using var bench = new SearchBench([new TestProbe("one")]);

        WeakReference typed = Begin(bench);
        await bench.EndedAsync();

        await Eventually.TrueAsync(() =>
        {
            GC.Collect();
            return !typed.IsAlive;
        });
        Assert.NotNull(await bench.Search.ReadAsync(NoStations));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference Begin(SearchBench bench)
        {
            var fields = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["one"] = new Dictionary<string, string> { ["community"] = "plant" } };
            _ = bench.BeginAsync(Request() with { Fields = fields });
            return new WeakReference(fields);
        }
    }

    // A device seen at its address, on the cable and as a neighbour is one:
    // what it says of itself goes before what another says of it, the
    // probes before in the catalog before the others, and it is a
    // neighbour's only when seen so alone.
    [Fact]
    public async Task ADeviceSeenManyWays_IsOne()
    {
        var addresses = new TestAddresses(
            Device("10.0.0.2", A, model: "CPU") with { OtherMacs = [Mac(B)] },
            Device("10.0.0.3", "020000000003"));
        var links = new TestLinks(null, Device("10.0.0.9", B, "press", model: "Station"), Device("10.0.0.2", A, "lathe", of: "switch"));
        await using var bench = new SearchBench([new TestProbe("one", addresses), new TestProbe("two", null, links)], networks: Network("10.0.0.1", 24));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(2, status.Devices.Count);
        SearchedDevice device = status.Devices.Single(each => each.Device.Model is not null);
        Assert.Equal(("CPU", "press", (string?)null), (device.Device.Model, device.Device.Name, device.Device.NeighbourOf));
        Assert.Equal((Ip("10.0.0.2"), Mac(A)), (device.Device.Address, device.Device.Mac));
        Assert.Equal([Ip("10.0.0.9")], device.OtherAddresses);
        Assert.Equal(["one", "two"], device.Probes);
        Assert.Equal([2, 1, 1], status.Sources.Select(source => source.Found));
    }

    // The MAC the system reached an address at is the device's there, unless
    // the table gives it to other addresses too, as it does a router's that
    // answers for them. Risk: a PLC seen on the cable and at its address
    // offered twice, or every PLC behind such a router shown as one.
    [Fact]
    public async Task TheMacAnAddressWasReachedAt_IsTheDevices()
    {
        var addresses = new TestAddresses(Device("10.0.0.2"), Device("10.0.0.3"), Device("10.0.0.4"), Device("10.0.0.5", B));
        var links = new TestLinks(null, Device(null, A, "press"));
        await using var bench = new SearchBench([new TestProbe("one", addresses, links)], networks: Network("10.0.0.1", 29));
        bench.Table = [(Ip("10.0.0.2"), Mac(A)), (Ip("10.0.0.3"), Mac("020000000009")), (Ip("10.0.0.4"), Mac("020000000009")), (Ip("10.0.0.5"), Mac("020000000005"))];

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(4, status.Devices.Count);
        Assert.Equal((Mac(A), "press"), Of("10.0.0.2"));
        Assert.Equal((null, null), Of("10.0.0.3"));
        Assert.Equal([Mac("020000000005")], status.Devices.Single(device => Equals(device.Device.Address, Ip("10.0.0.5"))).Device.OtherMacs);

        (System.Net.NetworkInformation.PhysicalAddress?, string?) Of(string address)
        {
            FoundDevice device = status.Devices.Single(each => Equals(each.Device.Address, Ip(address))).Device;
            return (device.Mac, device.Name);
        }
    }

    // A device is ready where a protocol that speaks to its controller
    // answered, and that address is the one it is offered at, with what the
    // server offers there; otherwise the reason it cannot be used is said.
    // Risk: a station made for an address nothing answers at, or a PLC whose
    // choices are guessed when its server told them.
    [Fact]
    public async Task ADevice_SaysWhetherAStationCanBeMadeForIt()
    {
        var addresses = new TestAddresses(Device("10.0.0.2", A, "ready"), Device("10.0.0.3", A), Device("10.0.0.4", B, "off"));
        var links = new TestLinks(null,
            Device(null, "02000000000A", "bare"), Device("192.168.9.9", "02000000000B", "outside"), Device("0.0.0.0", "02000000000C", "zeros"));
        var knock = new TestKnock(Ip("10.0.0.3"), Ip("192.168.9.9")) { Offers = new Dictionary<string, IReadOnlyList<string>> { ["policy"] = ["Strong"] } };
        await using var bench = new SearchBench([new TestProbe("one", addresses, links)], knock, networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(
            [("bare", DeviceState.NoAddress), ("off", DeviceState.ProtocolOff), ("outside", DeviceState.OutsideNetworks), ("ready", DeviceState.Ready), ("zeros", DeviceState.NoAddress)],
            status.Devices.Select(device => (device.Device.Name!, device.State)).Order());
        SearchedDevice ready = status.Devices.Single(device => device.State == DeviceState.Ready);
        Assert.Equal([new PlcAnswer(TestCatalog.Section, Ip("10.0.0.3"), new KnockAnswer(TestKnock.Port, new Dictionary<string, IReadOnlyList<string>> { ["policy"] = ["Strong"] }))], ready.Answers);
        Assert.Equal(Ip("10.0.0.3"), ready.Device.Address);
    }

    // The address a device is offered at is one a protocol answered at, or
    // else one in this computer's networks or in a range, before one it
    // names outside them. Risk: a station made for an address the search
    // could not even ask.
    [Fact]
    public async Task ADevice_IsOfferedAtTheAddressBestReached()
    {
        var links = new TestLinks(null, Device("203.0.113.7", A, "outside"), Device("10.0.0.3", B, "answered"));
        var addresses = new TestAddresses(Device("10.0.0.2", A), Device("10.0.0.4", B));
        var knock = new TestKnock(Ip("10.0.0.4"));
        await using var bench = new SearchBench([new TestProbe("one", null, links), new TestProbe("two", addresses)], knock, networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(
            [("answered", Ip("10.0.0.4")), ("outside", Ip("10.0.0.2"))],
            status.Devices.Select(device => (device.Device.Name!, device.Device.Address!)).OrderBy(each => each.Item1));
    }

    // Of two addresses a protocol answers at, a device is offered at the one
    // it answered for itself at, not at one another device gives it, whichever
    // answers first; the other is told beside it. Risk: a hostile device names
    // a PLC as its neighbour at an address of its own, answers there first, and
    // the station made for the PLC is pointed at it.
    [Fact]
    public async Task AnAddressAnotherDeviceGives_IsNotOfferedFirst()
    {
        var addresses = new TestAddresses((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
            address.Equals(Ip("10.0.0.2")) ? [Device("10.0.0.2", B), Device("10.0.0.2", A, of: "10.0.0.2")]
            : address.Equals(Ip("10.0.0.5")) ? [Device("10.0.0.5", A, "press")]
            : []));
        var knock = new TestKnock(Ip("10.0.0.2"), Ip("10.0.0.5"));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], knock, new SearchPace(TimeSpan.Zero, 1, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)), networks: Network("10.0.0.1", 29));

        SearchedDevice press = (await bench.RunAsync()).Devices.Single(device => device.Device.Name == "press");

        Assert.Equal(Ip("10.0.0.5"), press.Device.Address);
        Assert.Equal(Ip("10.0.0.5"), press.Answers[0].Address);
        Assert.Equal([Ip("10.0.0.2")], press.OtherAddresses);
    }

    // The MAC the system reached an address at goes only to the device a
    // probe found at that very address, in whichever of this computer's
    // networks, and never to one at an address beyond them, which the system
    // reaches through a router. Risk: devices made one by a MAC that is not
    // theirs.
    [Fact]
    public async Task TheMacReached_IsOnlyThatOfTheDeviceAtTheAddressAsked()
    {
        var addresses = new TestAddresses((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
            address.Equals(Ip("10.0.1.2")) ? [Device("10.0.1.2", name: "press"), Device("10.0.1.4", name: "lathe")]
            : address.Equals(Ip("192.168.5.2")) ? [Device("192.168.5.2", name: "far")]
            : []));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], networks: [Network("10.0.0.1", 29), Network("10.0.1.1", 29, "eth1")]);
        bench.Table = [(Ip("10.0.1.2"), Mac(A)), (Ip("192.168.5.2"), Mac(B))];

        SearchStatus status = await bench.RunAsync(Range("192.168.5.2", "192.168.5.2"));

        Assert.Equal(
            [("far", null), ("lathe", null), ("press", Mac(A))],
            status.Devices.Select(device => (device.Device.Name!, device.Device.Mac)).OrderBy(each => each.Item1));
    }

    // A device seen only in another's list of neighbours says whose, and on
    // which port. Risk: a PLC offered with nothing to tell where it is.
    [Fact]
    public async Task ADeviceSeenOnlyAsANeighbour_SaysWhose()
    {
        var links = new TestLinks(null, Device("10.0.0.3", A, "drill", of: "switch") with { NeighbourPort = "port 4" });
        await using var bench = new SearchBench([new TestProbe("one", null, links)], networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        FoundDevice device = Assert.Single(status.Devices).Device;
        Assert.Equal(("switch", "port 4"), (device.NeighbourOf, device.NeighbourPort));
    }

    // A device recognised at the address asked is knocked at at once, before
    // the rest of the addresses; and it is said to have no protocol only when
    // every address of it in reach was knocked at, or else untried. Risk: a
    // ready PLC shown only at the very end of a search, or one shown as
    // having no protocol where it was never asked.
    [Fact]
    public async Task ADeviceRecognisedAtTheAddressAsked_IsKnockedAtOnce()
    {
        var addresses = new TestAddresses((address, _) =>
            address.Equals(Ip("10.0.0.2")) ? Task.FromResult<IReadOnlyList<FoundDevice>>([Device("10.0.0.2", A)])
            : address.Equals(Ip("10.0.0.4")) ? new TaskCompletionSource<IReadOnlyList<FoundDevice>>().Task
            : Task.FromResult<IReadOnlyList<FoundDevice>>([]));
        var links = new TestLinks(null, Device("10.0.0.3", A));
        var knock = new TestKnock();
        await using var bench = new SearchBench(
            [new TestProbe("one", addresses, links)], knock, Fast with { Longest = TimeSpan.FromSeconds(1) }, networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(SearchState.OutOfTime, status.State);
        Assert.Equal([Ip("10.0.0.2")], knock.Knocked);
        Assert.Equal(DeviceState.Untried, Assert.Single(status.Devices).State);
    }

    // A protocol is asked only where a device was recognised, once for each
    // address, and an address a device says is its own is asked nothing when
    // it is in no network of this computer's and in no range. Risk: a server
    // of a plant that is no PLC knocked at, or a device that leads the
    // search to any machine it names.
    [Fact]
    public async Task OnlyARecognisedDeviceInReach_IsKnockedAt()
    {
        var addresses = new TestAddresses(Device("10.0.0.2", A), Device("10.0.0.2", A));
        var links = new TestLinks(null, Device("10.0.0.2", A), Device("203.0.113.7", B));
        var knock = new TestKnock();
        await using var bench = new SearchBench([new TestProbe("one", addresses, links)], knock, networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(SearchState.Finished, status.State);
        Assert.Equal([Ip("10.0.0.2")], knock.Knocked);
        Assert.DoesNotContain(Ip("203.0.113.7"), addresses.Asked);
    }

    // A protocol no bridge connects to a device's controller is not asked
    // about it. Risk: a device offered as ready over a protocol its station
    // would be refused on.
    [Fact]
    public async Task AProtocolThatDoesNotSpeakToTheController_IsNotAsked()
    {
        var knock = new TestKnock(Ip("10.0.0.2"));
        await using var bench = new SearchBench([new TestProbe("one", new TestAddresses(Device("10.0.0.2", A) with { Controller = "Other" }))], knock, networks: Network("10.0.0.1", 29));

        SearchStatus status = await bench.RunAsync();

        Assert.Empty(knock.Knocked);
        Assert.Equal(DeviceState.ProtocolOff, Assert.Single(status.Devices).State);
    }

    // A device named by others at an address in a network too large to go
    // through is asked there too, and so is one that one names in turn; its
    // source counts them.
    [Fact]
    public async Task ADeviceNamedInTheRestOfALargeNetwork_IsAskedToo()
    {
        var addresses = new TestAddresses((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
            address.Equals(Ip("10.1.0.2")) ? [Device("10.1.200.1", A, of: "x")]
            : address.Equals(Ip("10.1.200.1")) ? [Device("10.1.200.1", A, "press"), Device("10.1.201.1", B, of: "press")]
            : []));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], networks: Network("10.1.0.1", 16));

        SearchStatus status = await bench.RunAsync();

        Assert.Contains(Ip("10.1.201.1"), addresses.Asked);
        Assert.Equal((1025, 1025), (status.Sources[0].Done, status.Sources[0].Total));
        Assert.Equal(["press", null], status.Devices.Select(device => device.Device.Name));
    }

    // A probe listens once on each cable, whatever addresses this computer
    // has there; one kept off the cables says why and listens on none, and
    // the search goes on without it.
    [Fact]
    public async Task EachCable_IsListenedOnOnce()
    {
        var heard = new TestLinks(null);
        var obstacle = new ProbeObstacle("code", "label", "No permission.");
        var kept = new TestLinks(obstacle);
        await using var bench = new SearchBench(
            [new TestProbe("one", null, heard), new TestProbe("two", null, kept)],
            networks: [Network("10.0.0.1", 30), Network("10.0.1.1", 30), Network("10.0.2.1", 30, "eth1")]);

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(["eth0", "eth1"], heard.Heard);
        Assert.Empty(kept.Heard);
        Assert.Equal(
            [
                new SearchSource(SearchSourceKind.Link, "one", null, 2, 2, 0, null),
                new SearchSource(SearchSourceKind.Link, "two", null, 0, 0, 0, obstacle),
            ],
            status.Sources.Where(source => source.Kind == SearchSourceKind.Link));
    }

    // Of a link-local network no address is gone through, but its cable is
    // listened on and whoever answers there is asked, and it is a source only
    // then. Risk: a PLC wired straight to this computer never found, or
    // minutes spent on addresses nobody has.
    [Fact]
    public async Task ALinkLocalNetwork_IsListenedOn()
    {
        var addresses = new TestAddresses();
        await using var bench = new SearchBench(
            [new TestProbe("one", addresses, new TestLinks(null, Device("169.254.10.1", A)))], new TestKnock(Ip("169.254.10.1")), networks: Network("169.254.3.4", 16));
        SearchStatus status = await bench.RunAsync();

        Assert.Equal([Ip("169.254.10.1")], addresses.Asked);
        Assert.Equal(DeviceState.Ready, Assert.Single(status.Devices).State);
        Assert.Equal((SearchSourceKind.Network, 1, 1), (status.Sources[0].Kind, status.Sources[0].Done, status.Sources[0].Total));

        await using var silent = new SearchBench([new TestProbe("one", addresses, new TestLinks(null))], networks: Network("169.254.3.4", 16));
        Assert.DoesNotContain((await silent.RunAsync()).Sources, source => source.Kind == SearchSourceKind.Network);
    }

    // A device one of whose addresses a station's PLC is at is that
    // station's, whether the station names the address or a machine the
    // network resolves to it, and by the stations as they are when asked,
    // the kept results included. A name that resolves to nothing is no
    // device's, and one is resolved once. Risk: a second station made for a
    // PLC that has one.
    [Fact]
    public async Task ADeviceAStationReaches_IsThatStations()
    {
        int resolved = 0;
        var addresses = new TestAddresses(Device("10.0.0.2", A, "press"), Device("10.0.0.3", A), Device("10.0.0.4", B, "lathe"));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], new TestKnock(Ip("10.0.0.2")),
            resolve: (name, _) =>
            {
                Interlocked.Increment(ref resolved);
                return name == "lathe.plant" ? Task.FromResult<IPAddress[]>([Ip("10.0.0.4")]) : Task.FromException<IPAddress[]>(new System.Net.Sockets.SocketException());
            },
            networks: Network("10.0.0.1", 29));
        await bench.RunAsync();

        StationHost[] stations = [new("Press", "10.0.0.3"), new("Lathe", "lathe.plant"), new("Gone", "gone.plant")];
        SearchStatus used = await bench.EndedAsync(stations);
        await bench.EndedAsync(stations);
        SearchStatus after = await bench.EndedAsync();

        Assert.Equal([("lathe", "Lathe"), ("press", "Press")], used.Devices.Select(device => (device.Device.Name, device.Station)).Order());
        Assert.All(used.Devices, device => Assert.Equal(DeviceState.Used, device.State));
        Assert.DoesNotContain(after.Devices, device => device.State == DeviceState.Used);
        Assert.Equal(2, resolved);
    }

    // The names of the stations' hosts are resolved a few at once, and one
    // still blocked after its wait goes on counting. Tried with forty hosts
    // and a resolver that never answers nor heeds its token. Risk: stations
    // that name hosts nobody knows holding the threads the runs need.
    [Fact]
    public async Task HostsAreResolvedAFewAtOnce_ThoseThatNeverAnswerIncluded()
    {
        int asked = 0;
        var never = new TaskCompletionSource<IPAddress[]>();
        var addresses = new StationAddresses(
            (_, _) =>
            {
                Interlocked.Increment(ref asked);
                return never.Task;
            },
            TimeProvider.System);
        StationHost[] stations = [.. Enumerable.Range(0, 40).Select(at => new StationHost($"Station {at}", $"host{at}.plant"))];

        Assert.Empty(await addresses.OfAsync(stations));

        Assert.Equal(StationAddresses.MostAtOnce, asked);
    }

    // A name that found no room to be asked is asked at the next reading, and
    // one that was asked is not. Tried with as many slow names as are asked at
    // once before the one that waits. Risk: a few names nobody answers for
    // making every other station's PLC look free to be added again.
    [Fact]
    public async Task ANameThatFoundNoRoom_IsAskedAgain()
    {
        List<string> asked = [];
        var slow = new TaskCompletionSource<IPAddress[]>();
        var addresses = new StationAddresses(
            (name, _) =>
            {
                lock (asked)
                {
                    asked.Add(name);
                }

                return name == "known.plant" ? Task.FromResult<IPAddress[]>([Ip("10.0.0.2")]) : slow.Task;
            },
            TimeProvider.System);
        StationHost[] stations = [.. Enumerable.Range(0, StationAddresses.MostAtOnce).Select(at => new StationHost($"Station {at}", $"slow{at}.plant")), new StationHost("Line1", "known.plant")];

        Assert.Empty(await addresses.OfAsync(stations));
        slow.SetResult([]);

        Assert.Equal("Line1", (await addresses.OfAsync(stations))[Ip("10.0.0.2")]);
        Assert.Equal(StationAddresses.MostAtOnce + 1, asked.Count);
    }

    // One search at a time: asking while one runs begins none, whoever
    // asks and whatever for, and its results serve until they are too old or
    // a person asks again. Risk: every person who opens the window doubling
    // what the plant's network is asked.
    [Fact]
    public async Task OneSearch_IsEverybodys_AndItsResultsAreKept()
    {
        var release = new TaskCompletionSource();
        var addresses = new TestAddresses(async (_, ct) =>
        {
            await release.Task.WaitAsync(ct);
            return [];
        });
        var clock = new ManualClock();
        await using var bench = new SearchBench([new TestProbe("one", addresses)], clock: clock);
        SearchRequest request = Request(Range("10.0.0.1", "10.0.0.1"));

        Assert.Null(await bench.Search.ReadAsync(NoStations));
        Assert.True(await bench.BeginAsync(request));
        Assert.False(await bench.BeginAsync(request));
        Assert.Equal(SearchState.Running, (await bench.Search.ReadAsync(NoStations))!.State);

        release.SetResult();
        await bench.Search.Running;
        Assert.NotNull(await bench.Search.ReadAsync(NoStations));
        Assert.True(await bench.BeginAsync(request));
        await bench.Search.Running;

        clock.Advance(Fast.Kept);
        Assert.Null(await bench.Search.ReadAsync(NoStations));
    }

    // What has to be done before a search is done before anything is sent,
    // with the places it goes to; failing, no search is begun and the next
    // may be, and one asked meanwhile waits and is told it began none. Risk:
    // a plant's network searched with nothing in the audit log.
    [Fact]
    public async Task WhatGoesFirst_IsDoneBeforeAnythingIsSent()
    {
        // Silent until the second start is answered, so that the first search
        // cannot be over before it.
        var silent = new TaskCompletionSource<IReadOnlyList<FoundDevice>>();
        var addresses = new TestAddresses((_, _) => silent.Task);
        await using var bench = new SearchBench([new TestProbe("one", addresses)], networks: Network("10.0.0.1", 30));
        SearchRequest request = Request(Range("10.9.0.1", "10.9.0.2"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => bench.Search.StartAsync(request, _ => throw new InvalidOperationException()));
        Assert.Null(await bench.Search.ReadAsync(NoStations));

        IReadOnlyList<SearchPlace> told = [];
        var release = new TaskCompletionSource();
        Task<bool> first = bench.Search.StartAsync(request, async places =>
        {
            told = places;
            await release.Task;
        });
        Task<bool> second = bench.Search.StartAsync(request, _ => throw new InvalidOperationException());
        Assert.Null(await bench.Search.ReadAsync(NoStations));
        Assert.Empty(addresses.Asked);
        release.SetResult();

        Assert.Equal((true, false), (await first, await second));
        silent.SetResult([]);
        Assert.Equal(
            [new SearchPlace(SearchSourceKind.Network, "10.0.0.0/30", "eth0"), new SearchPlace(SearchSourceKind.Range, "10.9.0.1 - 10.9.0.2", null)],
            told);
        Assert.Equal(SearchState.Finished, (await bench.EndedAsync()).State);
        Assert.NotEmpty(addresses.Asked);
    }

    // A stop ends the search at once, with a probe that does not heed it and
    // addresses still to ask: what was found stays, with a device nobody
    // asked a protocol about said as such. Risk: a stop that leaves the
    // plant's network being asked.
    [Fact]
    public async Task AStop_EndsTheSearchAtOnce()
    {
        var addresses = new TestAddresses((_, _) => new TaskCompletionSource<IReadOnlyList<FoundDevice>>().Task);
        await using var bench = new SearchBench(
            [new TestProbe("one", addresses, new TestLinks(null, Device("10.0.0.2", A)))], new TestKnock(), Fast with { InFlight = 2 }, networks: Network("10.0.0.1", 24));
        await bench.BeginAsync(Request());
        await Eventually.TrueAsync(() => addresses.Asked.Count == 2);

        await bench.Search.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Ct);

        SearchStatus status = await bench.EndedAsync();
        Assert.Equal((SearchState.Stopped, 2), (status.State, addresses.Asked.Count));
        Assert.NotNull(status.Ended);
        Assert.Equal(DeviceState.Untried, Assert.Single(status.Devices).State);
        Assert.Equal(0, status.Sources[0].Done);
    }

    // A search ends at its longest time even when nobody stops it, and when
    // DataRelay stops. Risk: one nobody watches going on for ever.
    [Fact]
    public async Task ASearch_NeverOutlivesItsTime()
    {
        var silent = new TestAddresses((_, _) => new TaskCompletionSource<IReadOnlyList<FoundDevice>>().Task);
        await using (var bench = new SearchBench([new TestProbe("one", silent)], pace: Fast with { Longest = TimeSpan.FromMilliseconds(50) }))
        {
            Assert.Equal(SearchState.OutOfTime, (await bench.RunAsync(Range("10.0.0.1", "10.0.0.9"))).State);
        }

        var stopping = new SearchBench([new TestProbe("one", silent)]);
        await stopping.BeginAsync(Request(Range("10.0.0.1", "10.0.0.9")));
        await stopping.DisposeAsync();
        Assert.Equal(SearchState.Stopped, (await stopping.EndedAsync()).State);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => stopping.BeginAsync(Request()));
    }

    // Disposing the search waits for the search under way to end, stopped:
    // a probe still sending once the process lets go of it would answer
    // nobody. Tried with a search whose probe never answers. Risk: a process
    // that ends, or a host that disposes the probes, while a search is still
    // asking a plant's network.
    [Fact]
    public async Task Disposing_WaitsForTheSearchUnderWay()
    {
        var silent = new TestAddresses((_, _) => new TaskCompletionSource<IReadOnlyList<FoundDevice>>().Task);
        var bench = new SearchBench([new TestProbe("one", silent)]);
        await bench.BeginAsync(Request(Range("10.0.0.1", "10.0.0.9")));

        await bench.DisposeAsync();

        Assert.True(bench.Search.Running.IsCompleted);
    }

    // No more addresses are in flight than the pace allows, nor begun before
    // its time has passed since the one before. Risk: a plant's old devices
    // flooded.
    [Fact]
    public async Task ThePace_IsKept()
    {
        var counting = new Lock();
        int inFlight = 0;
        int most = 0;
        var addresses = new TestAddresses(async (_, ct) =>
        {
            lock (counting)
            {
                most = Math.Max(most, ++inFlight);
            }

            await Task.Delay(30, ct);
            lock (counting)
            {
                inFlight--;
            }

            return [];
        });
        await using (var bench = new SearchBench([new TestProbe("one", addresses)], pace: Fast with { InFlight = 3 }))
        {
            await bench.RunAsync(Range("10.0.0.1", "10.0.0.20"));
        }

        Assert.Equal(3, most);

        await using var slow = new SearchBench([new TestProbe("one", new TestAddresses())], pace: Fast with { Between = TimeSpan.FromMilliseconds(20) });
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        await slow.RunAsync(Range("10.0.0.1", "10.0.0.20"));
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(300));
    }

    // A piece that fails, or is silent past its wait, answered nothing: the
    // others' answers stand, and its failure is logged once in a search.
    // Risk: one probe's fault that ends every search, or that fills the log
    // with a line for each address.
    [Fact]
    public async Task AFailingOrSilentProbe_CostsOnlyItsOwnAnswers()
    {
        var failing = new TestAddresses((_, _) => throw new InvalidOperationException("broken"));
        var silent = new TestAddresses((_, _) => new TaskCompletionSource<IReadOnlyList<FoundDevice>>().Task, TimeSpan.FromMilliseconds(20));
        await using var bench = new SearchBench(
            [new TestProbe("one", failing), new TestProbe("two", silent), new TestProbe("three", new TestAddresses(Device("10.0.0.2", A)))]);

        SearchStatus status = await bench.RunAsync(Range("10.0.0.1", "10.0.0.9"));

        Assert.Equal((SearchState.Finished, 9), (status.State, status.Sources[0].Done));
        Assert.Single(status.Devices);
        Assert.Equal([5200], bench.Logger.Events);
    }

    // A probe that fails to say what keeps it off the cables listens on
    // none, and the search goes on with the rest. Risk: one probe's fault
    // that lets nobody search.
    [Fact]
    public async Task AProbeThatCannotSayItsObstacle_ListensOnNothing()
    {
        var broken = new TestLinks(null) { Fault = new InvalidOperationException("broken") };
        var heard = new TestLinks(null, Device(null, A));
        await using var bench = new SearchBench([new TestProbe("one", null, broken), new TestProbe("two", null, heard)], networks: Network("10.0.0.1", 30));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(SearchState.Finished, status.State);
        Assert.Empty(broken.Heard);
        Assert.Equal([0, 1], status.Sources.Where(source => source.Kind == SearchSourceKind.Link).Select(source => source.Found));
        Assert.Equal([5202], bench.Logger.Events);
    }

    // A fault of the search itself ends it, with no other address begun, says
    // so and is logged. Risk: a search that seems to run for ever, one shown
    // as stopped by a person, or a plant asked on for results nobody gets.
    [Fact]
    public async Task AFaultOfTheSearch_IsSaid()
    {
        var addresses = new TestAddresses(Device("10.0.0.2", A));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], pace: Fast with { InFlight = 1 }, networks: Network("10.0.0.1", 24));
        bench.TableFault = new InvalidOperationException("broken");

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(SearchState.Failed, status.State);
        Assert.Equal([Ip("10.0.0.2")], addresses.Asked);
        Assert.NotNull(status.Ended);
        Assert.Equal([5201], bench.Logger.Events);
    }

    // What devices make up is kept to a limit. Risk: a device listing
    // neighbours without end filling the memory.
    [Fact]
    public async Task WhatIsSeen_HasALimit()
    {
        var links = new TestLinks(null, [.. Enumerable.Range(0, SearchFindings.MostSightings + 5).Select(at => Device(null, $"02{at:X10}"))]);
        await using var bench = new SearchBench([new TestProbe("one", null, links)], networks: Network("10.0.0.1", 30));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(SearchFindings.MostSightings, status.Devices.Count);
        Assert.True(status.LeftOut);
    }

    // What devices say of their neighbours takes half of that limit at most,
    // and a search that left something out says so; one that kept everything
    // does not. Risk: one hostile device naming neighbours without end takes
    // the place of the PLCs that answer for themselves, and the search ends as
    // if there were none.
    [Fact]
    public async Task MadeUpNeighbours_LeaveRoomForWhatAnswersForItself()
    {
        FoundDevice[] neighbours = [.. Enumerable.Range(0, SearchFindings.MostSightings).Select(at => Device(null, $"02{at:X10}", of: "10.0.0.2"))];
        var addresses = new TestAddresses((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
            address.Equals(Ip("10.0.0.2")) ? neighbours : [Device(address.ToString())]));
        await using var bench = new SearchBench([new TestProbe("one", addresses)], networks: Network("10.0.0.1", 28));
        await using var quiet = new SearchBench([new TestProbe("one", new TestAddresses(Device("10.0.0.2")))], networks: Network("10.0.0.1", 28));

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(12, status.Devices.Count(device => device.Device.NeighbourOf is null));
        Assert.Equal(SearchFindings.MostNeighbours, status.Devices.Count(device => device.Device.NeighbourOf is not null));
        Assert.True(status.LeftOut);
        Assert.False((await quiet.RunAsync()).LeftOut);
    }

    // A probe that stopped at the most it keeps on a cable makes the search
    // say it left something out. Risk: a hostile device filling a cable's
    // list with made up ones, and a person told that the PLC they look for is
    // not there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProbeThatStoppedAtItsMost_IsSaid(bool leftOut)
    {
        var links = new TestLinks(null, Device(null, A)) { LeftOut = leftOut };
        await using var bench = new SearchBench([new TestProbe("one", null, links)], networks: Network("10.0.0.1", 30));

        Assert.Equal(leftOut, (await bench.RunAsync()).LeftOut);
    }

    // As many ranges as a search takes, the limit itself, are accepted and
    // gone through. Risk: the largest request a person may make refused for
    // being at the limit.
    [Fact]
    public async Task AsManyRangesAsASearchTakes_AreAccepted()
    {
        var addresses = new TestAddresses();
        await using var bench = new SearchBench([new TestProbe("one", addresses)]);

        Assert.True(await bench.BeginAsync(Request([.. Enumerable.Repeat(Range("10.0.0.1", "10.0.0.1"), SearchRequest.MostRanges)])));
        await bench.EndedAsync();

        Assert.NotEmpty(addresses.Asked);
    }

    // Beyond the addresses it goes through, a search asks at most
    // SearchRun.MostExtra more, those where devices were seen on the cables
    // or named by others in a network too large to go through, and those
    // they name in turn: the count is kept across the rounds, and the search
    // says it left some out. Tried with
    // 600 devices on a cable at addresses not gone through, each naming a
    // neighbour at another. Risk: a device naming neighbours without end
    // keeping a search on a plant's network for as long as it likes, or
    // keeping a PLC from being asked with nobody told.
    [Fact]
    public async Task WhatIsAskedBeyondTheAddressesGoneThrough_HasALimit()
    {
        const int seen = 600;
        static string First(int at) => $"10.0.{16 + (at / 250)}.{1 + (at % 250)}";
        static string Second(int at) => $"10.0.{32 + (at / 250)}.{1 + (at % 250)}";
        var cable = new TestLinks(null, [.. Enumerable.Range(0, seen).Select(at => Device(First(at), $"02{at:X10}"))]);
        Dictionary<string, int> named = Enumerable.Range(0, seen).ToDictionary(First);
        var addresses = new TestAddresses((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
            named.TryGetValue(address.ToString(), out int at)
                ? [Device(First(at), $"02{at:X10}"), Device(Second(at), $"03{at:X10}", of: "switch")]
                : []));
        await using var bench = new SearchBench([new TestProbe("one", addresses, cable)], networks: Network("10.0.0.1", 16));
        int gone = Network("10.0.0.1", 16).Addresses().Count();

        SearchStatus status = await bench.RunAsync();

        Assert.Equal(gone + SearchRun.MostExtra, addresses.Asked.Count);
        Assert.True(status.LeftOut);
    }

    // More ranges than a search takes are refused whole. Risk: a request
    // that keeps every other person's search waiting.
    [Fact]
    public async Task TooManyRanges_AreRefused()
    {
        await using var bench = new SearchBench([]);

        await Assert.ThrowsAsync<ArgumentException>(() => bench.BeginAsync(
            Request([.. Enumerable.Repeat(Range("10.0.0.1", "10.0.0.1"), SearchRequest.MostRanges + 1)])));
    }
}
