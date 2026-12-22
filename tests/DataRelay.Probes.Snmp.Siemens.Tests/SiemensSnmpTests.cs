using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using DataRelay.Probes.Snmp.Tests;
using Xunit;

namespace DataRelay.Probes.Snmp.Siemens.Tests;

// How a SIMATIC S7 CPU is told apart in what SNMP reads, against the
// recording of a 1515F (V2.8).
public sealed class SiemensSnmpTests
{
    private const string Cpu1515 = "Siemens, SIMATIC S7, CPU 1515F-2 PN, 6ES7 515-2FM01-0AB0, HW: Version 3, FW: Version V2.8.3, S C-X0X000000001";

    private static readonly SnmpPort[] Ports =
    [
        new("port-001.plcxb1.profinetxainterfacexb1036c", "Siemens, SIMATIC S7, Ethernet Port, X1 P1R"),
        new("port-001.plcxb1.profinetxainterfacexb2022c", "Siemens, SIMATIC S7, Ethernet Port, X2 P1"),
    ];

    // A CPU's description gives its model, order number and firmware, and
    // its name is the name of station of the interface it was asked at,
    // from that interface's port ids. Risk: a tile with the wrong model or
    // firmware, or a station proposed under another interface's name.
    [Theory]
    [InlineData("Siemens, SIMATIC S7, internal, X1", "plcxb1.profinetxainterfacexb1036c")]
    [InlineData("Siemens, SIMATIC S7, internal, X2", "plcxb1.profinetxainterfacexb2022c")]
    public void Recognise_ReadsTheCpuAndTheNameOfItsInterface(string onInterface, string name)
    {
        FoundDevice? device = SiemensSnmp.Instance.Recognise(new SnmpSystem(Cpu1515, null, onInterface, Ports));

        Assert.Equal(
            new FoundDevice(SiemensController.Instance.Name, "CPU 1515F-2 PN", "6ES7 515-2FM01-0AB0", "V2.8.3", name, null, null),
            device);
    }

    // With no interface known the name is the first port's name of station,
    // and with no port written as PROFINET writes it, the system's own
    // name. Risk: a CPU found with no name at all while it said one.
    [Theory]
    [InlineData(true, "plcxb1.profinetxainterfacexb1036c")]
    [InlineData(false, "plc-sys")]
    public void Recognise_NamesTheCpuFromAnyPortOrItsSystemName(bool profinetPorts, string name)
    {
        SnmpPort[] ports = profinetPorts ? Ports : [new SnmpPort("1", "Siemens, SIMATIC S7, Ethernet Port, X1 P1R")];

        Assert.Equal(name, SiemensSnmp.Instance.Recognise(new SnmpSystem(Cpu1515, "plc-sys", null, ports))?.Name);
    }

    // Only a SIMATIC S7 CPU is a device a station is made of: peripherals,
    // communication modules, panels, another maker's devices and a system
    // with no description are not recognised. Risk: an I/O module or a panel
    // offered as a PLC to create a station on.
    [Theory]
    [InlineData("Siemens, SIMATIC ET 200SP, IM155-6 PN ST, 6ES7 155-6AU01-0BN0, HW: Version 1, FW: Version V4.2.0")]
    [InlineData("Siemens, SIMATIC NET, CP 1543-1, 6GK7 543-1AX00-0XE0, HW: Version 1, FW: Version V3.0.0")]
    [InlineData("Siemens, SIMATIC HMI, TP700 Comfort, 6AV2 124-0GC01-0AX0")]
    [InlineData("Siemens, SIMATIC S7, internal, X1")]
    [InlineData("Phoenix Contact, AXC F 2152, 2404267")]
    [InlineData("")]
    [InlineData(null)]
    public void Recognise_LeavesOutAllButSimaticS7Cpus(string? description)
    {
        Assert.Null(SiemensSnmp.Instance.Recognise(new SnmpSystem(description, null, null, Ports)));
    }

    // A CPU description is read part by part: three parts are enough to find
    // the CPU, with no order number and no firmware; a fourth part is the order
    // number only when it is written as one; the firmware is the value after
    // "FW:" without the word "Version", and none when the field is absent or
    // empty. Risk: a CPU with a short description dropped, or a tile showing a
    // made-up order number or an empty firmware. Tried with three parts, a
    // fourth that is no order number, "FW:" with and without "Version", an
    // empty "FW:" and no "FW:".
    [Theory]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN", null, null)]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN, HW: Version 3, FW: Version V2.9", null, "V2.9")]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN, 6ES7 511-1AK02-0AB0, HW: Version 3, FW: V2.9", "6ES7 511-1AK02-0AB0", "V2.9")]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN, 6ES7 511-1AK02-0AB0, FW:", "6ES7 511-1AK02-0AB0", null)]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN, 6ES7 511-1AK02-0AB0, FW: Version", "6ES7 511-1AK02-0AB0", null)]
    [InlineData("Siemens, SIMATIC S7, CPU 1511-1 PN, 6ES7 511-1AK02-0AB0, HW: Version 3", "6ES7 511-1AK02-0AB0", null)]
    public void Recognise_ReadsTheOrderNumberAndFirmwareOnlyWhereTheyAreWritten(string description, string? order, string? firmware)
    {
        FoundDevice? device = SiemensSnmp.Instance.Recognise(new SnmpSystem(description, null, null, []));

        Assert.NotNull(device);
        Assert.Equal((order, firmware), (device.OrderNumber, device.Firmware));
    }

    // A port written as a SIMATIC device writes it is named by its last
    // part, as TIA Portal shows it; any other is not this bridge's. Risk: a
    // neighbour shown on a port named by a whole sentence, or a switch's
    // port cut to a word that means nothing.
    [Theory]
    [InlineData("Siemens, SIMATIC S7, Ethernet Port, X1 P2R", "X1 P2R")]
    [InlineData("Siemens, SIMATIC S7, X1 P1R", "X1 P1R")]
    [InlineData("Siemens, SIMATIC S7", null)]
    [InlineData("GigabitEthernet0/1", null)]
    [InlineData(null, null)]
    public void PortName_IsTheLastPartOfASimaticPort(string? description, string? name)
    {
        Assert.Equal(name, SiemensSnmp.Instance.PortName(new SnmpPort("port-002", description)));
    }

    // The recording of the 1515F, read by the probe through this bridge,
    // gives that CPU: model, order number, firmware, the name of station of
    // X1, the address asked, X1's MAC and those of its other interfaces and
    // ports. Risk: a real CPU's answer that the parts, each right alone,
    // read wrong together.
    [Fact]
    public async Task TheProbe_FindsTheRecorded1515F()
    {
        using var agent = new TestAgent(AtLoopback(TestAgent.Load("cpu-1515f.txt")));

        FoundDevice found = Assert.Single(await AtAsync(agent));

        Assert.Equal(
            new FoundDevice("Siemens", "CPU 1515F-2 PN", "6ES7 515-2FM01-0AB0", "V2.8.3", "plcxb1.profinetxainterfacexb1036c", IPAddress.Loopback, Mac("AC6417000083"))
            {
                OtherMacs = [Mac("AC6417000084"), Mac("AC6417000085"), Mac("AC6417000086"), Mac("AC6417000087"), Mac("AE6417000083")],
            },
            found);
    }

    // A CPU in the LLDP table of the recorded 1515F is found as its
    // neighbour, on the port named as TIA Portal names it, with its
    // management address and no MAC, since PROFINET names its chassis by
    // the name of station. The rows are made up in LLDP-MIB's layout: the
    // recording has none of a real neighbour. Risk: a CPU behind another
    // never shown, or shown without whose neighbour it is.
    [Fact]
    public async Task TheProbe_FindsACpuInTheLldpTable()
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = AtLoopback(TestAgent.Load("cpu-1515f.txt"));
        values[Mib.RemChassisIdSubtype.Then(1403, 2, 1)] = TestAgent.Value("int", "7");
        values[Mib.RemPortId.Then(1403, 2, 1)] = TestAgent.Value("str", "port-001.plcxb2.profinetxainterfacexb1036c");
        values[Mib.RemSysDesc.Then(1403, 2, 1)] = TestAgent.Value("str", Cpu1515);
        values[Mib.RemManAddrIfSubtype.Then(1403, 2, 1, 1, 4, 10, 0, 5, 13)] = TestAgent.Value("int", "2");
        using var agent = new TestAgent(values);

        FoundDevice neighbour = (await AtAsync(agent))[^1];

        Assert.Equal(
            ("plcxb2.profinetxainterfacexb1036c", IPAddress.Parse("10.0.5.13"), null, "plcxb1.profinetxainterfacexb1036c", "X1 P2R"),
            (neighbour.Name, neighbour.Address, neighbour.Mac, neighbour.NeighbourOf, neighbour.NeighbourPort));
    }

    private static Task<IReadOnlyList<FoundDevice>> AtAsync(TestAgent agent) =>
        new RunningSnmp(new SnmpProbe(), [SiemensSnmp.Instance], agent.Port)
            .AtAsync(IPAddress.Loopback, new Dictionary<string, string>(), TestContext.Current.CancellationToken);

    // The recording as if asked at 127.0.0.1, the test agent's address: the
    // index of X1's address in the LLDP table names the loopback instead.
    private static SortedDictionary<Oid, (byte Tag, byte[] Value)> AtLoopback(SortedDictionary<Oid, (byte Tag, byte[] Value)> values) =>
        new(values.ToDictionary(pair => Oid.Parse(pair.Key.ToString().Replace(".1.4.10.0.5.12", ".1.4.127.0.0.1", StringComparison.Ordinal)), pair => pair.Value));

    private static PhysicalAddress Mac(string hex) => PhysicalAddress.Parse(hex);
}
