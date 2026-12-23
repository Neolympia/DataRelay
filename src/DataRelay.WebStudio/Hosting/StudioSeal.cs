using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Hosting;

// The data key as the studio keeps things under it. Every folder holding
// something sealed is named, so with the key gone none of it is taken for an
// installation with nothing kept, where a new key may be made.
public static class StudioSeal
{
    public static DataSeal Of(string configurationPath, string secretsFolder, string dataDirectory, IDataKeyKeeper? keeper) =>
        EnginePreparation.SealOf(configurationPath, secretsFolder, keeper, [.. OwnFolders(dataDirectory)]);

    // The folders of the data folder where the studio keeps sealed files of
    // its own, the credentials' among them.
    public static IReadOnlyList<string> OwnFolders(string dataDirectory) =>
    [
        dataDirectory,
        Path.Combine(dataDirectory, "secrets"),
        AuditLog.DirectoryIn(dataDirectory),
        AuditCopySetup.DirectoryIn(dataDirectory),
        VersionFolder.DirectoryIn(dataDirectory),
        DraftFolder.DirectoryIn(dataDirectory),
        SnapshotPlace.FolderIn(dataDirectory),
        SessionKeyRing.DirectoryIn(dataDirectory),
    ];

    // Every kind of sealed file, each where it is kept: what a key from a
    // key copy has to open to be the key they were sealed with.
    public static IReadOnlyList<SealedFolder> KeptIn(string configurationPath, string secretsFolder, string dataDirectory, DataSeal seal) =>
    [
        StationFile.SealedIn(configurationPath, seal),
        StationFile.OnlineSealedIn(configurationPath, seal),
        VersionFolder.SealedIn(dataDirectory, seal),
        DraftFolder.SealedIn(dataDirectory, seal),
        FourEyesSwitch.SealedIn(dataDirectory, seal),
        SealedSecrets.SealedIn(secretsFolder, seal),
        AccessSetup.FolderIn(dataDirectory, seal),
        AuditCopySetup.FolderIn(dataDirectory, seal),
        SnapshotPlace.SealedIn(dataDirectory, seal),
        SessionKeyRing.FolderIn(dataDirectory, seal),
        LogAliases.SealedIn(dataDirectory, seal),
    ];
}
