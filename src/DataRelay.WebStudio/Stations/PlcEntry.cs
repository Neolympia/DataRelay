namespace DataRelay.WebStudio.Stations;

// A saved station's PLC as the editor's panel lists it. Name and Endpoint are
// what the file says, even when they cannot be used, so the panel can show
// which station the entry is.
public sealed record PlcEntry(string Id, string? Name, string? Endpoint, PlcState State);
