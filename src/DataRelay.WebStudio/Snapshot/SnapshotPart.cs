using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Common;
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

    public const string CredentialWord = "credential";

    private readonly Func<string, bool> _holds;
    private readonly Func<byte[], string?>? _leadsTo;
    private readonly SealedFolder? _sealed;

    private SnapshotPart(string name, string word, string folder, bool wholeTree, Func<string, bool> holds, SealedFolder? sealedAs = null, Func<byte[], string?>? leadsTo = null)
    {
        Name = name;
        Word = word;
        Folder = folder;
        WholeTree = wholeTree;
        _holds = holds;
        _sealed = sealedAs;
        _leadsTo = leadsTo;
    }

    public string Name { get; }

    // What one of its files is, for the audit log.
    public string Word { get; }

    public string Folder { get; }

    // Whether the part reaches into subfolders; the others look at the
    // folder's own files only, since some of them sit in the data folder's root.
    public bool WholeTree { get; }

    public bool Holds(string path) => _holds(path);

    // What a file of the part is called, a sealed one as what it holds, and
    // what it says, out of its seal: sealed twice, the same content gives two
    // files with nothing in common. One that will not open is told by its
    // bytes.
    public (string Name, byte[] Said) Told(SnapshotEntry file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_sealed is null)
        {
            return (file.Path, file.Content);
        }

        string name = Path.GetFileNameWithoutExtension(file.Path);
        return (name, _sealed.Unseal(name, file.Content) ?? file.Content);
    }

    // Where what a file says leads: the database a credential opens, without
    // its password, the server the audit log is copied to with the
    // certificates it is trusted by. Null for a part that leads nowhere, or for
    // a file that does not say.
    public string? LeadsTo(byte[] said) => _leadsTo?.Invoke(said);

    private static string? Database(byte[] said) =>
        SealedSecrets.CredentialIn(said) is { } credential && EngineSetup.Catalog.Provider(credential.Provider)?.Format.Read(credential.Connection)?.Parts is { } parts
            ? $"server {Quoted(parts.Server)}, database {Quoted(parts.Database)}, login {Quoted(parts.Login)}"
            : null;

    private static string? CopyServer(byte[] said) =>
        AuditCopySettings.TargetIn(said) is not { } target ? null
            : target.Fingerprints() is { Count: > 0 } trusted ? $"{Quoted(target.Destination)}, trusting {string.Join(", ", trusted)}"
            : Quoted(target.Destination);

    private static string Quoted(string? given) => given is null ? "none" : GivenName.Quoted(given);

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
    public static IReadOnlyList<SnapshotPart> In(string dataDirectory, string stations, string secrets, string protocols, DataSeal seal)
    {
        string users = UserStore.FileName + DataSeal.Extension;
        string fourEyes = FourEyesSwitch.FileName + DataSeal.Extension;
        string auditCopyTarget = AuditCopySettings.FileName + DataSeal.Extension;
        return
        [
            new(Stations, "station", stations, false, IsSealed, StationFile.SealedIn(stations, seal)),
            new(Online, "online station", StationFile.OnlineIn(stations), false, IsSealed, StationFile.OnlineSealedIn(stations, seal)),
            new(Drafts, "approvals of", DraftFolder.DirectoryIn(dataDirectory), false, IsSealed, DraftFolder.SealedIn(dataDirectory, seal)),
            new(FourEyes, "four eyes switch", dataDirectory, false, path => path == fourEyes, FourEyesSwitch.SealedIn(dataDirectory, seal)),
            new(Credentials, CredentialWord, secrets, false, IsSealed, SealedSecrets.SealedIn(secrets, seal), Database),
            new(Accounts, "account", dataDirectory, false, path => path == users),
            new(AuditCopy, "audit copy setting", AuditCopySetup.DirectoryIn(dataDirectory), false, path => path == auditCopyTarget, AuditCopySetup.FolderIn(dataDirectory, seal), CopyServer),
            new(Https, "HTTPS file", Path.Combine(dataDirectory, "https"), false, path => path == "certificate.pfx"),
            new(Protocols, "protocol file", protocols, true, path => ProtocolFolders.IsKept(EngineSetup.Catalog, path) && !path.EndsWith(".saving", StringComparison.Ordinal)),
        ];
    }

    private static bool IsSealed(string path) => path.EndsWith(DataSeal.Extension, StringComparison.Ordinal);
}
