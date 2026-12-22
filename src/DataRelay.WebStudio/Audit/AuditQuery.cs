namespace DataRelay.WebStudio.Audit;

// What an auditor is looking for. Every filter left null lets everything
// through; From is inclusive and To exclusive, so consecutive periods never
// show an entry twice. Actor matches the name whoever acted gave, Target the
// station, account or certificate acted on, both ignoring case. Before is
// where the previous page stopped, null for the newest entries.
public sealed record AuditQuery(
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Actor = null,
    AuditAction? Action = null,
    string? Target = null,
    AuditCursor? Before = null,
    int Limit = AuditQuery.DefaultLimit)
{
    public const int DefaultLimit = 100;

    // The limit asked for, within what one page may hold.
    public int PageSize => Math.Clamp(Limit, 1, AuditLog.MaxResults);

    public bool Matches(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return (From is null || entry.Time >= From)
            && (To is null || entry.Time < To)
            && (Actor is null || string.Equals(entry.Actor.Name, Actor, StringComparison.OrdinalIgnoreCase))
            && (Action is null || entry.Action == Action)
            && (Target is null || string.Equals(entry.Target, Target, StringComparison.OrdinalIgnoreCase));
    }

    // Whether a month's file can hold anything in the period, so the months
    // outside it are never read. A file whose month is unknown is read.
    public bool MayBeIn(DateTimeOffset? month)
    {
        return month is not { } start
            || ((From is null || start.AddMonths(1) > From) && (To is null || start < To));
    }
}
