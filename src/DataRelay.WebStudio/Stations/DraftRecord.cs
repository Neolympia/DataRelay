namespace DataRelay.WebStudio.Stations;

// Who saved a station's file since it was last applied, each named once, and
// who then approved it, null for nobody yet. Both are about the one text the
// stamp is of: beside any other they say nothing.
public sealed record DraftRecord(string Stamp, IReadOnlyList<string> SavedBy, Approval? Approval);

// Who approved a station's file, and when, as the audit log's entry says.
public sealed record Approval(string By, DateTimeOffset At);
