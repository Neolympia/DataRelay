namespace DataRelay.Probes.Profinet;

// What a device says of itself over PROFINET, as a bridge reads it: the ids
// PROFIBUS & PROFINET International gives its maker and the maker gives the
// device, the maker's name for its kind (the type of station), its name of
// station, its order number and its firmware ("V4.0.0"). Whatever the device
// did not say is null: on the cable it says the first four, at an address
// its kind, order number and firmware alone.
public sealed record ProfinetDevice(
    ushort? Vendor,
    ushort? Device,
    string? StationType,
    string? StationName,
    string? OrderNumber = null,
    string? Firmware = null);
