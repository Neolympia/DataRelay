namespace DataRelay.WebStudio.Audit;

// A page of the log, newest first. Next is the value to pass as before for
// the page after this one, and null when no older entry matches.
public sealed record AuditPage(IReadOnlyList<AuditFound> Entries, AuditCursor? Next);
