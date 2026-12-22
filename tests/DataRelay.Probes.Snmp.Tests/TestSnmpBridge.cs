using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Snmp.Tests;

// A bridge for the probe's tests: it recognises a system whose description
// starts with "Test CPU", whose model is the rest, and names a port by what
// follows "Test port " in its description.
internal sealed class TestSnmpBridge : ISnmpBridge
{
    private const string CpuPrefix = "Test CPU ";
    private const string PortPrefix = "Test port ";

    public string Probe => SnmpProbe.ProbeName;

    public string Controller => "Test";

    public FoundDevice? Recognise(SnmpSystem system) =>
        system.Description?.StartsWith(CpuPrefix, StringComparison.Ordinal) == true
            ? new FoundDevice(Controller, system.Description[CpuPrefix.Length..], null, null, system.Name, null, null)
            : null;

    public string? PortName(SnmpPort port) =>
        port.Description?.StartsWith(PortPrefix, StringComparison.Ordinal) == true ? port.Description[PortPrefix.Length..] : null;
}
