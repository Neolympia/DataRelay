using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using DataRelay.Engine.Tests.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Search;

// A search on networks, a MAC table and probes a test says, with no wait
// between addresses.
internal sealed class SearchBench : IAsyncDisposable, IComputerNetworks, IMacTable
{
    public static readonly StationHost[] NoStations = [];

    private readonly DeviceSearch _search;

    public SearchBench(IReadOnlyList<TestProbe> probes, TestKnock? knock = null, SearchPace? pace = null, TimeProvider? clock = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null, params SearchNetwork[] networks)
    {
        Networks = networks;
        PieceCatalog test = TestCatalog.Instance;
        var catalog = new PieceCatalog(test.Controllers, test.Protocols, test.Bridges, test.Providers, probes, []);
        var protocols = new PlcProtocols([new TestRunningProtocol(test.Protocols[0], new FakePlcSessionFactory(), knock: knock)]);
        _search = new DeviceSearch(new SearchParts(
            catalog, probes, protocols, this, this, pace ?? Fast, clock ?? TimeProvider.System,
            resolve ?? ((_, _) => Task.FromResult<IPAddress[]>([])), Logger));
    }

    public static SearchPace Fast { get; } = new(TimeSpan.Zero, 32, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

    public RecordingLogger Logger { get; } = new();

    public DeviceSearch Search => _search;

    public IReadOnlyList<SearchNetwork> Networks { get; }

    public (IPAddress Address, PhysicalAddress Mac)[] Table { get; set; } = [];

    // Thrown when the table is read.
    public Exception? TableFault { get; set; }

    public IReadOnlyList<SearchNetwork> All() => Networks;

    public IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> Read() => TableFault is null ? Table : throw TableFault;

    public static IPAddress Ip(string text) => IPAddress.Parse(text);

    public static PhysicalAddress Mac(string text) => PhysicalAddress.Parse(text);

    public static SearchNetwork Network(string address, int prefix, string card = "eth0") =>
        ComputerNetworks.Of(card, card, Mac("020000000099"), Ip(address), prefix)!;

    public static SearchRange Range(string first, string last)
    {
        Assert.True(SearchRange.TryRead(first, last, out SearchRange? range, out _));
        return range;
    }

    public static FoundDevice Device(string? address, string? mac = null, string? name = null, string? of = null, string? model = null) =>
        new(TestCatalog.Name, model, null, null, name, address is null ? null : Ip(address), mac is null ? null : Mac(mac), of);

    public static SearchRequest Request(params SearchRange[] ranges) =>
        new(ranges, new Dictionary<string, IReadOnlyDictionary<string, string>>());

    // Begun with nothing to do first.
    public Task<bool> BeginAsync(SearchRequest request) => _search.StartAsync(request, _ => Task.CompletedTask);

    // The search begun and gone through to its end.
    public async Task<SearchStatus> RunAsync(params SearchRange[] ranges)
    {
        Assert.True(await BeginAsync(Request(ranges)));
        return await EndedAsync();
    }

    public async Task<SearchStatus> EndedAsync(params StationHost[] stations)
    {
        await _search.Running;
        SearchStatus? status = await _search.ReadAsync(stations);
        Assert.NotNull(status);
        return status;
    }

    public ValueTask DisposeAsync() => _search.DisposeAsync();
}
