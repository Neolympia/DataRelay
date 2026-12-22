namespace DataRelay.WebStudio.Stations;

// What asking a station's PLC for a string's declared length gave. Found
// carries the length and the probes it took; Detail says why it was not
// found, or why the PLC could not be reached.
public sealed record LengthAnswer(BrowseStatus Status, int? Length = null, int Probes = 0, string? Detail = null);
