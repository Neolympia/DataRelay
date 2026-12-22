using System.Net;
using System.Net.NetworkInformation;
using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

// What the reader makes of an agent's answers: texts, MAC addresses and the
// addresses of LLDP neighbours, each read only as what it is.
public sealed class AgentReaderTests
{
    // A text an agent wrote is kept only when it is plain printable ASCII,
    // from the space (0x20) to the tilde (0x7E) both included, in an octet
    // string and not empty; any other byte (a control byte below 0x20, 0x7F, a
    // byte from 0x80) or another type (an integer whose byte is a letter)
    // makes it no text. Tried with the sysDescr, which the agent was asked
    // with the sysName it lacks, so the reader asks again for the description
    // alone. Risk: a description with binary bytes shown to a person or
    // matched by a bridge, or a text with a space in it refused.
    [Theory]
    [InlineData("str", "A B~", "A B~")]
    [InlineData("hex", "411F", null)]
    [InlineData("hex", "417F", null)]
    [InlineData("hex", "4180", null)]
    [InlineData("hex", "", null)]
    [InlineData("int", "65", null)]
    public async Task ADescription_IsKeptOnlyAsPlainPrintableText(string type, string value, string? expected)
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = new() { [Mib.SysDescr] = TestAgent.Value(type, value) };

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        Assert.Equal((expected, null), (agent.System.Description, agent.System.Name));
    }

    // The MAC of an interface is six bytes, not all zero: an all-zero one
    // (an interface with none), one of four bytes and one of seven are no
    // MAC, and one that is zero but for its last byte is. Neither the agent's
    // MAC nor its list of MACs holds what is no MAC. Risk: a PLC shown with a
    // MAC of zeros or made of a part of something else, matched later with
    // another device.
    [Theory]
    [InlineData("020000000001", true)]
    [InlineData("000000000001", true)]
    [InlineData("000000000000", false)]
    [InlineData("01020304", false)]
    [InlineData("02000000000100", false)]
    public async Task AnInterfacesMac_IsSixBytesNotAllZero(string hex, bool isMac)
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = Agent();
        values[Mib.IfPhysAddress.Then(2)] = TestAgent.Value("hex", hex);

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        PhysicalAddress[] expected = isMac ? [PhysicalAddress.Parse(hex)] : [];
        Assert.Equal(expected, agent.Macs);
        Assert.Equal(isMac ? expected[0] : null, agent.Mac);
    }

    // Six bytes that are not an octet string, here an integer written in six
    // bytes, are no MAC either. Risk: a number an agent put where a MAC
    // goes shown as a PLC's MAC.
    [Fact]
    public async Task AnInterfacesMac_IsNoneInAValueThatIsNotAnOctetString()
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = Agent();
        values[Mib.IfPhysAddress.Then(2)] = (BerTag.Integer, [2, 0, 0, 0, 0, 1]);

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        Assert.Equal((null, 0), (agent.Mac, agent.Macs.Count));
    }

    // A neighbour's MAC is its chassis id only when the chassis id's subtype
    // says it is a MAC address (4) and the id is six bytes; the same six bytes
    // under another subtype (7, a locally assigned text) are no MAC. Risk: a
    // neighbour named by its station name shown with a MAC made of a name's
    // letters.
    [Theory]
    [InlineData("4", "020000000009", true)]
    [InlineData("7", "020000000009", false)]
    [InlineData("7", "706c633031", false)]
    public async Task ANeighboursMac_IsItsChassisIdOnlyWhenTheSubtypeSaysMac(string subtype, string hex, bool isMac)
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = Agent();
        values[Mib.RemChassisIdSubtype.Then(5, 1, 1)] = TestAgent.Value("int", subtype);
        values[Mib.RemChassisId.Then(5, 1, 1)] = TestAgent.Value("hex", hex);
        values[Mib.RemSysDesc.Then(5, 1, 1)] = TestAgent.Value("str", "Test CPU 2");

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        Assert.Equal(isMac ? PhysicalAddress.Parse(hex) : null, Assert.Single(agent.Neighbours).Mac);
    }

    // A neighbour's address is read only from a row written as an IPv4
    // address of a neighbour: the row's time mark, local port and index, then
    // address subtype 1, length 4 and four arcs of 0 to 255. A row of an IPv6
    // address, of a subtype other than 1, of a length other than 4, with an
    // arc past 255 or of more arcs gives the neighbour no address, and
    // nothing throws. Risk: a neighbour shown at an address that is another
    // one (an arc of 256 cut to 0), or a search stopped by one agent's
    // strange row.
    [Theory]
    [InlineData("5.1.1.1.4.10.0.5.13", "10.0.5.13")]
    [InlineData("5.1.1.1.4.10.0.5.255", "10.0.5.255")]
    [InlineData("5.1.1.1.4.10.0.5.256", null)]
    [InlineData("5.1.1.1.4.10.0.5.13.7", null)]
    [InlineData("5.1.1.1.4.10.0.5", null)]
    [InlineData("5.1.1.1.5.10.0.5.13", null)]
    [InlineData("5.1.1.2.4.10.0.5.13", null)]
    [InlineData("5.1.1.2.16.32.1.13.184.0.0.0.0.0.0.0.0.0.0.0.1", null)]
    public async Task ANeighboursAddress_IsReadOnlyFromARowOfAnIpV4Address(string row, string? address)
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = Agent();
        values[Mib.RemSysDesc.Then(5, 1, 1)] = TestAgent.Value("str", "Test CPU 2");
        values[Mib.RemManAddrIfSubtype.Then([.. row.Split('.').Select(uint.Parse)])] = TestAgent.Value("int", "2");

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        Assert.Equal(address is null ? null : IPAddress.Parse(address), Assert.Single(agent.Neighbours).Address);
    }

    // The interface the address was asked at is named by its description, and
    // a neighbour's port by its id beside its description: the id as written
    // when it is text, its bytes in hexadecimal when they are not (a MAC).
    // Tried with interfaces 1 and 2 described, the address on 2, and two
    // neighbours, one whose port id is a name and one whose is six bytes.
    // Risk: a device shown on another interface than the one that answered,
    // or the port a neighbour is plugged into, which a bridge reads a station
    // name from, lost.
    [Fact]
    public async Task TheInterfaceAskedAt_IsNamedByItsDescription_AndANeighboursPortByItsId()
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = Agent();
        values[Mib.IfDescr.Then(1)] = TestAgent.Value("str", "Loopback");
        values[Mib.IfDescr.Then(2)] = TestAgent.Value("str", "PN-IO X1");
        values[Mib.RemSysDesc.Then(5, 1, 1)] = TestAgent.Value("str", "Test CPU 2");
        values[Mib.RemPortId.Then(5, 1, 1)] = TestAgent.Value("str", "port-001.plc02");
        values[Mib.RemPortDesc.Then(5, 1, 1)] = TestAgent.Value("str", "X1 P1");
        values[Mib.RemSysDesc.Then(5, 2, 2)] = TestAgent.Value("str", "Test CPU 3");
        values[Mib.RemPortId.Then(5, 2, 2)] = TestAgent.Value("hex", "020000000009");

        SnmpAgent? agent = await ReadAsync(values);

        Assert.NotNull(agent);
        Assert.Equal("PN-IO X1", agent.System.Interface);
        Assert.Equal([new SnmpPort("port-001.plc02", "X1 P1")], agent.Neighbours.Single(neighbour => neighbour.LocalPort == "1").System.Ports);
        Assert.Equal([new SnmpPort("020000000009", null)], agent.Neighbours.Single(neighbour => neighbour.LocalPort == "2").System.Ports);
    }

    // An agent at 127.0.0.1 on its interface 2, which has a MAC.
    private static SortedDictionary<Oid, (byte Tag, byte[] Value)> Agent() => new()
    {
        [Mib.SysDescr] = TestAgent.Value("str", "Test CPU 1"),
        [Mib.IfPhysAddress.Then(2)] = TestAgent.Value("hex", "020000000002"),
        [Mib.LocManAddrIfSubtype.Then(1, 4, 127, 0, 0, 1)] = TestAgent.Value("int", "2"),
        [Mib.LocManAddrIfId.Then(1, 4, 127, 0, 0, 1)] = TestAgent.Value("int", "2"),
    };

    private static async Task<SnmpAgent?> ReadAsync(SortedDictionary<Oid, (byte Tag, byte[] Value)> values)
    {
        using var agent = new TestAgent(values);
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");
        return await AgentReader.ReadAsync(session, IPAddress.Loopback, CancellationToken.None, TestContext.Current.CancellationToken);
    }
}
