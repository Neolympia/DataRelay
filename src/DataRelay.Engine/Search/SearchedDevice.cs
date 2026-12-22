using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// A device as everything a search saw of it says together: one, however
// many probes, cables and interfaces it was seen through. Device's address
// is the one to make a station with, where a protocol answered if any did,
// and OtherAddresses the rest; Probes are those that saw it, by name; Station
// is whose PLC it is when Used.
public sealed record SearchedDevice(
    FoundDevice Device,
    IReadOnlyList<IPAddress> OtherAddresses,
    IReadOnlyList<string> Probes,
    IReadOnlyList<PlcAnswer> Answers,
    DeviceState State,
    string? Station);
