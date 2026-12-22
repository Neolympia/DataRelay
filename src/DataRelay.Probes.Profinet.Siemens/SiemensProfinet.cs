using System.Text.RegularExpressions;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet.Siemens;

// How a SIMATIC S7 CPU says who it is over PROFINET, the bridge between the
// Siemens controller and the PROFINET probe. On the cable a 1515F (V2.8)
// answers with vendor 0x002A, device 0x010E and the type of station
// "S7-1500", and says neither its order number nor its firmware; at an
// address the test bench (a 1516-3) says no ids but its kind ("S7-1500" and
// a name in brackets), "6ES7 516-3AP03-0AB0" and V4.0.0.
public sealed partial class SiemensProfinet : IProfinetBridge
{
    public static readonly SiemensProfinet Instance = new();

    private const ushort Maker = 0x002A;

    // The high byte of the device id, taken as the class of device: 1 in the
    // CPUs seen.
    private const int CpuClass = 0x01;

    private SiemensProfinet()
    {
    }

    public string Probe => ProfinetProbe.ProbeName;

    public string Controller => SiemensController.Instance.Name;

    public FoundDevice? Recognise(ProfinetDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        return IsCpu(device)
            ? new FoundDevice(Controller, device.StationType, device.OrderNumber, device.Firmware, device.StationName, null, null)
            : null;
    }

    private static bool IsCpu(ProfinetDevice device) => device is { Vendor: null, Device: null }
        ? device.OrderNumber is { } order && CpuOrderNumber().IsMatch(order)
        : device.Vendor == Maker && device.Device >> 8 == CpuClass;

    // SIMATIC S7's order numbers, the hardened SIPLUS ones (6AG) included,
    // whose first two digits are the family and the CPUs in it: S7-1200 (21),
    // S7-300 (31), S7-400 (41), S7-1500 and ET 200SP (51). From the maker's
    // catalogue; only 516 has been seen answering.
    [GeneratedRegex(@"^(?:6ES7|6AG[12]) (?:21|31|41|51)\d-\w{5}-\w{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex CpuOrderNumber();
}
