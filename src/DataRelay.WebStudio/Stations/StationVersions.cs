using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// A station's versions as they are read: the list, one of them, and where one
// differs from what runs and from the saved file. Going back to one is a
// change, so it is StationEditor's.
public sealed class StationVersions(VersionFolder versions, StationFolder folder, OnlineStations online, PieceCatalog catalog)
{
    // Null for an id nothing is known of. A deleted station still has its
    // versions, and one never applied has none yet.
    public IReadOnlyList<VersionSummary>? ListOf(string id)
    {
        IReadOnlyList<(int Number, StationVersion? Version)> all = versions.AllOf(id);
        string? running = online.ById(id)?.Json;
        if (all.Count == 0 && running is null && !(StationId.IsValid(id) && folder.Holds(id)))
        {
            return null;
        }

        int? runs = Running(all, running);
        return [.. all.Select(version => new VersionSummary(version.Number, version.Version?.Origin, version.Number == runs))];
    }

    public Reply Read(string id, int number)
    {
        (SealedState state, StationVersion? version) = versions.Open(id, number);
        return version is null
            ? Refused(id, number, state)
            : Reply.Ok(new VersionDetail(number, version.Origin, number == Running(versions.AllOf(id), online.ById(id)?.Json), version.Text));
    }

    public async Task<Reply> CompareAsync(string id, int number, CancellationToken ct)
    {
        (SealedState state, StationVersion? version) = versions.Open(id, number);
        if (version is null)
        {
            return Refused(id, number, state);
        }

        string? saved = StationId.IsValid(id) ? await folder.ReadAsync(id, ct) : null;
        return Reply.Ok(new VersionComparison(Differences(version.Text, online.ById(id)?.Json), Differences(version.Text, saved)));
    }

    private static Reply Refused(string id, int number, SealedState state) => StationAnswers.Edit(EditRefusals.ForVersion(id, number, state));

    // The newest version with the text that runs. None, when what runs was
    // put there by restoring a snapshot, whose versions stayed behind.
    private static int? Running(IReadOnlyList<(int Number, StationVersion? Version)> all, string? running) =>
        all.Where(version => running is not null && version.Version?.Text == running).Select(version => (int?)version.Number).FirstOrDefault();

    private IReadOnlyList<VersionDifference>? Differences(string version, string? other) =>
        other is null
            ? null
            : [.. ConfigurationDiff.Compare(version, other, catalog).Select(difference => new VersionDifference(difference.Path, difference.Online, difference.Offline))];
}
