using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Snapshot;

// One folder of what a snapshot takes, and which of its files: a path is
// relative to the folder, with '/' between its parts. A part takes only what
// it names, so a file nobody thought of stays out rather than coming back
// from an old snapshot.
public sealed class SnapshotPart
{
    public const string Stations = "stations";
    public const string Online = "online";
    public const string Drafts = "drafts";
    public const string FourEyes = "four-eyes";
    public const string Credentials = "credentials";
    public const string Accounts = "accounts";
    public const string AuditCopy = "audit-copy";
    public const string Https = "https";
    public const string Protocols = "protocols";

    private readonly Func<string, bool> _holds;

    private SnapshotPart(string name, string folder, bool wholeTree, Func<string, bool> holds)
    {
        Name = name;
        Folder = folder;
        WholeTree = wholeTree;
        _holds = holds;
    }

    public string Name { get; }

    public string Folder { get; }

    // Whether the part reaches into subfolders; the others look at the
    // folder's own files only, since some of them sit in the data folder's root.
    public bool WholeTree { get; }

    public bool Holds(string path) => _holds(path);

    // Left out on purpose: the data key, which the snapshot must not open
    // itself with; the audit log and the stations' versions, which a restore
    // would take back in time; the dictionary of the logs' aliases, which a
    // restore would rid of every value learnt since, leaving the newer lines
    // untellable; the sessions' keys, the closed sessions and the sign-in
    // locks, which would reopen sessions closed since and lift locks; the
    // local channel's folder, which says where a running DataRelay answers; and
    // whatever else sits in the protocols' folders (each protocol says what counts, through
    // ProtocolFolders.IsKept), a file there half saved among it. The
    // HTTPS certificate is DataRelay's own, where SelfSignedCertificate keeps
    // it: one the plant provides is the plant's to keep, wherever it is.
    public static IReadOnlyList<SnapshotPart> In(string dataDirectory, string stations, string secrets, string protocols)
    {
        string users = UserStore.FileName + DataSeal.Extension;
        string fourEyes = FourEyesSwitch.FileName + DataSeal.Extension;
        string auditCopyTarget = AuditCopySettings.FileName + DataSeal.Extension;
        return
        [
            new(Stations, stations, false, IsSealed),
            new(Online, StationFile.OnlineIn(stations), false, IsSealed),
            new(Drafts, DraftFolder.DirectoryIn(dataDirectory), false, IsSealed),
            new(FourEyes, dataDirectory, false, path => path == fourEyes),
            new(Credentials, secrets, false, IsSealed),
            new(Accounts, dataDirectory, false, path => path == users),
            new(AuditCopy, AuditCopySetup.DirectoryIn(dataDirectory), false, path => path == auditCopyTarget),
            new(Https, Path.Combine(dataDirectory, "https"), false, path => path == "certificate.pfx"),
            new(Protocols, protocols, true, path => ProtocolFolders.IsKept(EngineSetup.Catalog, path) && !path.EndsWith(".saving", StringComparison.Ordinal)),
        ];
    }

    private static bool IsSealed(string path) => path.EndsWith(DataSeal.Extension, StringComparison.Ordinal);
}
