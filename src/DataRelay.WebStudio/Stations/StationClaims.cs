namespace DataRelay.WebStudio.Stations;

// What a station's file says that another's may clash with.
public sealed record StationClaims(string? Name, string? Credential);
