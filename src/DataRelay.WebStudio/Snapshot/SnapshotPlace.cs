using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Snapshot;

// Where a snapshot is taken from and put back into, and where the one waiting
// for the next start and the record of the last one are kept: the same for
// the studio and for a start restoring one.
public sealed class SnapshotPlace(string dataDirectory, string stations, string protocols, DataSeal seal)
{
    private readonly SealedFolder _kept = SealedIn(dataDirectory, seal);

    public SnapshotFolders Folders { get; } = new(
        SnapshotPart.In(dataDirectory, stations, Path.Combine(dataDirectory, "secrets"), protocols, seal),
        AccessSetup.FolderIn(dataDirectory, seal));

    public bool CanBeRestored(SnapshotContent content, byte[]? key) =>
        Folders.CanBeRestored(content, key) && Folders.CanBeWritten(content, Path.Combine(FolderIn(dataDirectory), "trial"));

    public LastSnapshot Last => new(_kept);

    public PendingRestore Pending => new(_kept);

    public FourEyesSwitch FourEyes => new(dataDirectory, seal);

    public bool LetsRestore(Role restorer) => !FourEyes.On || RoleCapabilities.Of(restorer, []).Contains(Capability.ManageFourEyes);

    public ClosedSessions Sessions(TimeProvider clock) => new(clock, AccessSetup.FolderIn(dataDirectory, seal));

    public static string FolderIn(string dataDirectory) => Path.Combine(dataDirectory, "snapshot");

    public static SealedFolder SealedIn(string dataDirectory, DataSeal seal) => new(FolderIn(dataDirectory), "snapshot", seal);
}
