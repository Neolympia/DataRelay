using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;
using DataRelay.Probes.Profinet.Tests;
using Xunit;

namespace DataRelay.Probes.Profinet.Siemens.Tests;

// How a SIMATIC S7 CPU is told apart in what PROFINET reads, against the
// recordings of a 1515F (V2.8) and of the test bench.
public sealed class SiemensProfinetTests
{
    // Only Siemens' devices of the class of the CPUs are ones a station is
    // made of: another class, another maker and a device that does not say
    // its ids are not. Risk: an I/O module offered as a PLC to create a
    // station on.
    [Theory]
    [InlineData(0x002A, 0x010E, true)]
    [InlineData(0x002A, 0x0301, false)]
    [InlineData(0x00B0, 0x010E, false)]
    [InlineData(null, null, false)]
    public void Recognise_TakesSiemensCpusAlone(int? vendor, int? device, bool cpu)
    {
        Assert.Equal(cpu, SiemensProfinet.Instance.Recognise(new ProfinetDevice((ushort?)vendor, (ushort?)device, "x", "y")) is not null);
    }

    // A device that says no ids is a CPU by its order number: the CPUs of
    // S7-1200, S7-300, S7-400, S7-1500 and ET 200SP and their SIPLUS
    // versions, not the modules of the same families. Ids, when said, decide
    // alone. Risk: an ET 200 interface module offered as a PLC, or a CPU
    // missing.
    [Theory]
    [InlineData("6ES7 516-3AP03-0AB0", true)]
    [InlineData("6ES7 512-1DK01-0AB0", true)]
    [InlineData("6ES7 214-1AG40-0XB0", true)]
    [InlineData("6ES7 315-2EH14-0AB0", true)]
    [InlineData("6ES7 412-2EK07-0AB0", true)]
    [InlineData("6AG1 515-2AM01-7AB0", true)]
    [InlineData("6ES7 155-6AU01-0BN0", false)]
    [InlineData("6ES7 521-1BL00-0AB0", false)]
    [InlineData("6GK7 543-1AX00-0XE0", false)]
    [InlineData("6AV2 124-0GC01-0AX0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Recognise_WithoutIds_GoesByTheOrderNumber(string? order, bool cpu)
    {
        Assert.Equal(cpu, SiemensProfinet.Instance.Recognise(new ProfinetDevice(null, null, "x", null, order, "V1.0.0")) is not null);
        Assert.Null(SiemensProfinet.Instance.Recognise(new ProfinetDevice(0x00B0, 0x010E, "x", null, order, "V1.0.0")));
    }

    // The test bench's recorded entry, read by the probe through this
    // bridge, gives that CPU: its model, order number and firmware. Risk: a
    // PLC whose SNMP is off and that the search misses.
    [Fact]
    public async Task TheProbe_FindsTheRecordedBenchAtItsAddress()
    {
        using var mapper = new TestMapper(request =>
            [Recorded.Lookup(Recorded.ActivityOf(request), Recorded.SequenceOf(request), entry: Recorded.SequenceOf(request) == 0)]);

        FoundDevice found = Assert.Single(await new CmLookup([SiemensProfinet.Instance], mapper.Port)
            .AtAsync(IPAddress.Loopback, new Dictionary<string, string>(), TestContext.Current.CancellationToken));

        Assert.Equal(new FoundDevice("Siemens", "S7-1500 (BENCH)", "6ES7 516-3AP03-0AB0", "V4.0.0", null, IPAddress.Loopback, null), found);
    }

    // The recorded answer of the 1515F, read by the probe through this
    // bridge, gives that CPU: its family, its name of station, its address
    // and its MAC. Risk: a real CPU's answer that the parts, each right
    // alone, read wrong together. The network fails once it has answered,
    // which ends the search with what it heard: how long the search listens
    // plays no part.
    [Fact]
    public async Task TheProbe_FindsTheRecorded1515F()
    {
        using var frames = new TestFrames(request => [Recorded.Answer(Recorded.IdOf(request))], fails: true);
        var running = new RunningProfinet(new ProfinetProbe(), [SiemensProfinet.Instance], frames, Timeout.InfiniteTimeSpan);

        FoundDevice found = Assert.Single((await running.OnAsync(Recorded.Link, new Dictionary<string, string>(), TestContext.Current.CancellationToken)).Devices);

        Assert.Equal(
            new FoundDevice("Siemens", "S7-1500", null, null, "plcxb1.profinetxainterfacexb1036c", IPAddress.Parse("10.0.5.12"), PhysicalAddress.Parse("AC6417000083")),
            found);
    }
}
