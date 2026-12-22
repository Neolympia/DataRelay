namespace DataRelay.Engine.Configuration;

// Where a station came from and the exact text it was read from.
public sealed record StationSource(string File, string Json);
