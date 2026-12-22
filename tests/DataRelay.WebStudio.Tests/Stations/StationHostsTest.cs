using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Search;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed class StationHostsTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-hosts-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // A station counts where it runs and where its file says, the running
    // one first, one whose file was deleted included; a draft without a name
    // goes by its id, and one that names no PLC is left out. Risk: a PLC in
    // use offered as free because its file was edited or deleted.
    [Fact]
    public async Task AStationCounts_WhereItRunsAndWhereItsFileSays()
    {
        StationFolder folder = TestStationFolder.In(_directory);
        var online = new OnlineStations(new Dictionary<string, StationSource>
        {
            ["Press"] = new("press.sealed", StationConfigJson.Serialize(TestStation.Config("Press").ReachedAt("10.0.0.1"))),
            ["Saw"] = new("saw.sealed", StationConfigJson.Serialize(TestStation.Config("Saw").ReachedAt("10.0.0.9"))),
        });
        await folder.WriteAsync("press", StationConfigJson.Serialize(TestStation.Config("Press").ReachedAt("10.0.0.2")), Ct);
        await folder.WriteAsync("draft", StationConfigJson.Serialize(TestStation.Config(" ").ReachedAt("10.0.0.3")), Ct);
        await folder.WriteAsync("empty", StationConfigJson.Serialize(TestStation.Config("Empty").ReachedAt("")), Ct);

        IReadOnlyList<StationHost> hosts = await new StationHosts(folder, online, TestCatalog.Instance).ListAsync(Ct);

        Assert.Equal([new StationHost("Press", "10.0.0.1"), new StationHost("Saw", "10.0.0.9")], hosts.Take(2));
        Assert.Equal(
            [new StationHost("draft", "10.0.0.3"), new StationHost("Press", "10.0.0.2")],
            hosts.Skip(2).OrderBy(host => host.Host == "10.0.0.2"));
    }
}
