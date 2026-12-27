using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Tests.Stations;

// A station folder as the studio keeps it, encrypted under a key that lives in
// a subfolder of its own, so that a test counting the files in the folder
// counts stations only. The key is made by the first save.
internal static class TestStationFolder
{
    public static StationFolder In(string directory) =>
        new(directory, SealOf(directory));

    // What was applied from that folder, as the next start finds it.
    public static OnlineFolder OnlineIn(string directory) => new(directory, SealOf(directory));

    // The versions of the stations applied from there.
    public static VersionFolder VersionsIn(string directory) => new(directory, SealOf(directory));

    // In a folder of its own, as its file is no station's.
    public static FourEyesSwitch FourEyesIn(string directory) => new(FourEyesFolderIn(directory), SealOf(directory));

    public static string FourEyesFolderIn(string directory) => Path.Combine(directory, "own");

    // Who saved and approved the stations of that folder, beside what runs.
    public static DraftApprovals ApprovalsIn(string directory, OnlineStations online) =>
        new(FourEyesIn(directory), new DraftFolder(directory, SealOf(directory)), VersionsIn(directory), online);

    // Applies the saved file as it is now, whatever was looked at before; one
    // that is not there, or will not open, has no stamp to give.
    public static async Task<EditOutcome> ApplySavedAsync(this StationEditor editor, string directory, string id, AuditActor by, string? reason, CancellationToken ct)
    {
        var online = new OnlineStations(new Dictionary<string, StationSource>());
        var overview = new StationOverview(In(directory), online, ApprovalsIn(directory, online), TestCatalog.Instance);
        return await editor.ApplyAsync(id, (await overview.CompareAsync(id, ct))?.Stamp ?? "of no file", by, reason, ct);
    }

    public static DataSeal SealOf(string directory) => new(Path.Combine(directory, "secrets"), new PlainKeyKeeper(), directory);
}
