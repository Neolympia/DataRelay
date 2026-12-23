namespace DataRelay.WebStudio.Stations;

// One version of a station: the exact text it was applied with, and how it
// came to run. Kept as it was made: nothing changes a version afterwards.
public sealed record StationVersion(VersionOrigin Origin, string Text);

// Who applied it, when and why, as the audit log's entry says; From is the
// version it was made from when somebody went back to one, null when the
// station's saved file was applied. ApprovedBy is who approved that file, null
// when nobody did: going back to a version needs nobody.
public sealed record VersionOrigin(DateTimeOffset At, string? By, string Reason, int? From, string? ApprovedBy);
