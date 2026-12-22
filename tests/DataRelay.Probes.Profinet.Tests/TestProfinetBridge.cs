using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet.Tests;

// A bridge for the probe's tests: it recognises the vendor given, or, for
// none, any device that says its order number.
internal sealed class TestProfinetBridge(ushort? vendor) : IProfinetBridge
{
    public string Probe => ProfinetProbe.ProbeName;

    public string Controller => "Test";

    public FoundDevice? Recognise(ProfinetDevice device) =>
        device.Vendor == vendor && (vendor is not null || device.OrderNumber is not null)
            ? new FoundDevice(Controller, device.StationType, device.OrderNumber, device.Firmware, device.StationName, null, null)
            : null;
}
