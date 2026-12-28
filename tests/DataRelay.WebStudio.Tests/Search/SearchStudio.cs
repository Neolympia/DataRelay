using System.Net;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Hosting;

namespace DataRelay.WebStudio.Tests.Search;

// A studio whose one probe asks for a password of reading, finds what it is
// given to and cannot listen on the cables, with an integrator signed in.
// Nothing is sent on the network. The search goes through this computer's own
// networks, whatever they are, so a test never waits for its end.
internal static class SearchStudio
{
    public const string Integrator = "Ivo";
    public const string Password = "Ivo's long enough secret";

    // No search reaches it: it is in no network nor range.
    public const string DeviceAddress = "203.0.113.9";

    // At any address it is asked about, the one device, at each of its own.
    public static TestAddresses Addresses(params string[] others) => new((_, _) => Task.FromResult<IReadOnlyList<FoundDevice>>(
    [
        .. others.Prepend(DeviceAddress).Select(address =>
            new FoundDevice(TestCatalog.Name, "CPU 1", "6ES7", "V1", "press", IPAddress.Parse(address), System.Net.NetworkInformation.PhysicalAddress.Parse("0200000000AB"))),
    ]));

    // The protocol's servers answer as the knock given, or are switched off.
    public static async Task<(StudioHost Host, HttpClient Client)> StartAsync(TestAddresses addresses, IPlcKnock? knock = null)
    {
        IDeviceProbe[] probes = [new TestProbe("test", addresses, new TestLinks(new ProbeObstacle("code", "label", "Not on this computer."))) { Fields = [new SectionField("community", "label", null, [], "public"), new SectionField("retries", "label", null, [], "3")] }];
        StudioHost host = await StudioHost.StartAsync(
            probes: probes,
            catalog: knock is null ? null : TestCatalog.With(protocol => new TestRunningProtocol(protocol, new UnreachablePlc(), knock: knock), probes: probes));
        await host.AdminAsync();
        return (host, await host.SignedInAsync(Integrator, Password, Role.Integrator));
    }
}
