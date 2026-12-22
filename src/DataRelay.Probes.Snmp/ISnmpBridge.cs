using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Snmp;

// How the SNMP probe tells one controller's devices from what agents say:
// the format of a description and of a port's name is the maker's. It is
// the probe's bridge to that controller, in the catalog; the probe asks
// every bridge it was started with about every system it reads.
public interface ISnmpBridge : IProbeBridge
{
    // The device a system is, when it is one of this controller's that a
    // station can be made of: its model, order number, firmware and name,
    // with Address and Mac left null, which the probe fills from where it
    // read the system. Null for anything else, the controller's own
    // peripherals included.
    FoundDevice? Recognise(SnmpSystem system);

    // A port of a device it recognised, by the short name the maker's tools
    // show; null when the port is not written as this controller's are.
    string? PortName(SnmpPort port);
}
