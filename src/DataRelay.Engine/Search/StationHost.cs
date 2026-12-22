namespace DataRelay.Engine.Search;

// A station and the machine its PLC's address names: an IP address, or a
// name the network resolves.
public sealed record StationHost(string Station, string Host);
