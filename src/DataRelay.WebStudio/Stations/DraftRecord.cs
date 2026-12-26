namespace DataRelay.WebStudio.Stations;

// Who saved a station's file since it was last applied, each named once,
// whether the text was saved through a service's key, with no person yet
// answering for it, and who then approved it, null for nobody yet. All of it
// is about the one text the stamp is of: beside any other it says nothing.
public sealed record DraftRecord(string Stamp, IReadOnlyList<string> SavedBy, bool ByKey, Approval? Approval);

// Who approved a station's file, and when, as the audit log's entry says.
public sealed record Approval(string By, DateTimeOffset At);
