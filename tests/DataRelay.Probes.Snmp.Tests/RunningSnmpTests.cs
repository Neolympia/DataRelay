using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

// The SNMP probe at an address: what it gives back, read through its
// bridges.
public sealed class RunningSnmpTests
{
    private static readonly PhysicalAddress First = PhysicalAddress.Parse("02-00-00-00-00-01");
    private static readonly PhysicalAddress Second = PhysicalAddress.Parse("02-00-00-00-00-02");
    private static readonly PhysicalAddress Neighbour = PhysicalAddress.Parse("02-00-00-00-00-09");

    // A recognised agent is a device at the address asked, with the MAC of
    // the interface its LLDP puts that address on and its other MACs; each
    // recognised neighbour comes with its address, its MAC when its chassis
    // is named by one, whose neighbour it is and on which port, named by the
    // agent's bridge; what no bridge recognises is left out. Risk: a PLC
    // shown with the MAC of another of its interfaces, a neighbour without
    // the way to reach it, or a switch shown as a PLC.
    [Fact]
    public async Task At_GivesTheRecognisedAgentAndNeighbours()
    {
        using var agent = new TestAgent(Agent("Test CPU 1", "cell-1"));

        IReadOnlyList<FoundDevice> found = await AtAsync(agent, new Dictionary<string, string>());

        Assert.Equal(
            [
                new FoundDevice("Test", "1", null, null, "cell-1", IPAddress.Loopback, Second) { OtherMacs = [First] },
                new FoundDevice("Test", "2", null, null, "cell-2", IPAddress.Parse("10.0.5.13"), Neighbour, "cell-1", "P1"),
            ],
            found);
    }

    // An agent with no sysName is recognised all the same, with no name: the
    // first request asks for the description and the name, and the agent
    // answers that one is missing, so the description is asked for alone.
    // Risk: a CPU that leaves its sysName out never found, or found with
    // the description of another.
    [Fact]
    public async Task At_GivesTheRecognisedAgentThatHasNoName()
    {
        using var agent = new TestAgent(Agent("Test CPU 1", null));

        IReadOnlyList<FoundDevice> found = await AtAsync(agent, new Dictionary<string, string>());

        FoundDevice device = found[0];
        Assert.Equal(("1", null, IPAddress.Loopback), (device.Model, device.Name, device.Address));
    }

    // The neighbours of an agent no bridge recognises, a managed switch for
    // one, still count: whose neighbour they are is the agent's name, or its
    // address when it has none, and the port is the agent's own description
    // of it. Risk: the PLCs behind a switch, with no address or out of
    // reach, never shown.
    [Theory]
    [InlineData("switch-3", "switch-3")]
    [InlineData(null, "127.0.0.1")]
    public async Task At_GivesTheNeighboursOfAnUnrecognisedAgent(string? name, string neighbourOf)
    {
        using var agent = new TestAgent(Agent("Switch", name));

        FoundDevice found = Assert.Single(await AtAsync(agent, new Dictionary<string, string>()));

        Assert.Equal(("2", neighbourOf, "Test port P1"), (found.Model, found.NeighbourOf, found.NeighbourPort));
    }

    // The community typed for the search is the one sent; with none typed,
    // the field's own, "public". Risk: an agent asked with a community
    // nobody typed, or a typed one ignored.
    [Theory]
    [InlineData("reading", "reading")]
    [InlineData("", "public")]
    [InlineData(null, "public")]
    public async Task At_AsksWithTheCommunityTyped(string? typed, string sent)
    {
        using var agent = new TestAgent(_ => []);
        Dictionary<string, string> fields = typed is null ? [] : new() { ["community"] = typed };

        Assert.Empty(await AtAsync(agent, fields));
        Assert.Equal(sent, agent.Last?.Community);
    }

    // An address where nothing answers gives no device, within the probe's
    // Wait. Risk: an empty address slowing the search past its wait, its
    // result then lost.
    [Fact]
    public async Task At_GivesNothing_WhereNothingAnswers()
    {
        using var agent = new TestAgent(_ => []);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.Empty(await AtAsync(agent, new Dictionary<string, string>()));
        Assert.True(clock.Elapsed < Running(agent).Wait, $"Took {clock.Elapsed}.");
    }

    // An address the system will not send to, the broadcast of a range
    // typed by hand, gives no device instead of an error: Linux refuses to
    // connect to it, Windows sends it and nothing answers. Risk: one address
    // of a range stopping the whole search.
    [Fact]
    public async Task At_GivesNothing_WhereTheSystemWillNotSend()
    {
        using var agent = new TestAgent(_ => []);

        Assert.Empty(await Running(agent).AtAsync(IPAddress.Broadcast, new Dictionary<string, string>(), TestContext.Current.CancellationToken));
    }

    // The probe asks addresses and listens on no cable, and is started only
    // with bridges that read SNMP. Risk: a bridge of another probe handed
    // over, failing at the first device instead of at the start.
    [Fact]
    public void Start_TakesSnmpBridgesAlone()
    {
        IRunningProbe running = new SnmpProbe().Start(new ProbeStart([new TestSnmpBridge()], NullLoggerFactory.Instance));

        Assert.NotNull(running.Addresses);
        Assert.Null(running.Links);
        Assert.Throws<ArgumentException>(() => new SnmpProbe().Start(new ProbeStart([new OtherBridge()], NullLoggerFactory.Instance)));
    }

    private static RunningSnmp Running(TestAgent agent) => new(new SnmpProbe(), [new TestSnmpBridge()], agent.Port);

    private static Task<IReadOnlyList<FoundDevice>> AtAsync(TestAgent agent, IReadOnlyDictionary<string, string> fields) =>
        Running(agent).AtAsync(IPAddress.Loopback, fields, TestContext.Current.CancellationToken);

    // An agent at 127.0.0.1, on its interface 2, with one port and two
    // neighbours on it: a test CPU and something no bridge knows.
    private static SortedDictionary<Oid, (byte Tag, byte[] Value)> Agent(string description, string? name)
    {
        SortedDictionary<Oid, (byte, byte[])> values = new()
        {
            [Mib.SysDescr] = TestAgent.Value("str", description),
            [Mib.IfPhysAddress.Then(1)] = TestAgent.Value("hex", "020000000001"),
            [Mib.IfPhysAddress.Then(2)] = TestAgent.Value("hex", "020000000002"),
            [Mib.LocPortId.Then(1)] = TestAgent.Value("str", "p1"),
            [Mib.LocPortDesc.Then(1)] = TestAgent.Value("str", "Test port P1"),
            [Mib.LocManAddrIfSubtype.Then(1, 4, 127, 0, 0, 1)] = TestAgent.Value("int", "2"),
            [Mib.LocManAddrIfId.Then(1, 4, 127, 0, 0, 1)] = TestAgent.Value("int", "2"),
            [Mib.RemChassisIdSubtype.Then(5, 1, 1)] = TestAgent.Value("int", "4"),
            [Mib.RemChassisId.Then(5, 1, 1)] = TestAgent.Value("hex", "020000000009"),
            [Mib.RemPortId.Then(5, 1, 1)] = TestAgent.Value("str", "x"),
            [Mib.RemSysName.Then(5, 1, 1)] = TestAgent.Value("str", "cell-2"),
            [Mib.RemSysDesc.Then(5, 1, 1)] = TestAgent.Value("str", "Test CPU 2"),
            [Mib.RemSysDesc.Then(5, 1, 2)] = TestAgent.Value("str", "Panel"),
            [Mib.RemManAddrIfSubtype.Then(5, 1, 1, 1, 4, 10, 0, 5, 13)] = TestAgent.Value("int", "2"),
        };
        if (name is not null)
        {
            values[Mib.SysName] = TestAgent.Value("str", name);
        }

        return values;
    }

    private sealed class OtherBridge : IProbeBridge
    {
        public string Probe => SnmpProbe.ProbeName;

        public string Controller => "Test";
    }
}
