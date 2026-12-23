using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Stations;

// The rule of four eyes, in one place: whose a saved file is, whether it
// needs a second person before it goes online, and who that may be. An
// approval is for one exact text, so any other saved over it is without one.
// Who saved a file is kept with four eyes off too, or whoever saved it just
// before they were turned on could approve it.
public sealed class DraftApprovals(FourEyesSwitch fourEyes, DraftFolder drafts, VersionFolder versions, OnlineStations online)
{
    // Where a saved text stands. Ran is that it runs, or is what was last
    // applied: whoever went back to its version would need nobody either.
    // SavedBy is null when nobody is known to have saved it.
    public sealed record Standing(bool Ran, IReadOnlyList<string>? SavedBy, Approval? Approval)
    {
        public bool NeedsApproval => !Ran && Approval is null;
    }

    public Standing Of(string id, string text)
    {
        DraftRecord? record = drafts.Read(id) is { } kept && kept.Stamp == StationStamp.Of(text) ? kept : null;
        bool ran = text == online.ById(id)?.Json || text == versions.LastApplied(id)?.Text;
        return new Standing(ran, ran ? [] : record?.SavedBy, record?.Approval);
    }

    // What the page shows of a saved text's approval, null when it needs none.
    public DraftApproval? ViewOf(string id, string? text)
    {
        if (text is null || !fourEyes.On || text == online.ById(id)?.Json)
        {
            return null;
        }

        Standing standing = Of(id, text);
        return standing.Ran ? null : new DraftApproval(standing.SavedBy, standing.Approval);
    }

    // Why a saved text cannot go online yet, null when it can.
    public EditOutcome? Withheld(Standing standing) => fourEyes.On && standing.NeedsApproval ? EditRefusals.NotApproved : null;

    // A person with a session of their own, who has not saved the text since
    // it was last applied: a key is held by a system, and an AI that proposes
    // a change would otherwise be the one to let it through.
    public static EditOutcome? RefusedTo(AuditActor by, Standing standing)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(standing);
        return by.Via != AuditActor.Session ? EditRefusals.ApprovedByAPerson
            : !standing.NeedsApproval ? EditRefusals.NothingToApprove
            : standing.SavedBy is not { } savedBy ? EditRefusals.SavedByUnknown
            : savedBy.Contains(by.Name, StringComparer.OrdinalIgnoreCase) ? EditRefusals.OwnChange
            : null;
    }

    public void Approve(string id, string text, Standing standing, Approval approval)
    {
        ArgumentNullException.ThrowIfNull(standing);
        drafts.Write(id, new DraftRecord(StationStamp.Of(text), standing.SavedBy ?? [], approval));
    }

    // Writes who saved a text, around the writing of its file: before it, so
    // a disk that refuses this leaves the file as it was, and taken back when
    // it refuses the file. Everybody who saved since the station was last
    // applied stays named, or two saves would be enough for the first of the
    // two to approve their own work. The same text saved again changes
    // nothing, its approval included.
    public async Task SavingAsync(string id, string? before, string text, AuditActor by, Func<Task> save)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(save);
        IReadOnlyList<string>? savedBy = before is null ? [] : Of(id, before).SavedBy;
        if (text == before && savedBy is not null)
        {
            await save();
            return;
        }

        string name = by.Name ?? AuditActor.Nobody;
        DraftRecord? previous = drafts.Read(id);
        drafts.Write(id, new DraftRecord(StationStamp.Of(text), [.. (savedBy ?? []).Where(other => !other.Equals(name, StringComparison.OrdinalIgnoreCase)), name], null));
        try
        {
            await save();
        }
        catch
        {
            drafts.PutBack(id, previous);
            throw;
        }
    }

    public void Forget(string id) => drafts.PutBack(id, null);
}
