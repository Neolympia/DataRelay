using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.Hosting;

// Tells whoever started the process what runs and what was left out. A
// station that stays out is not an error of the process, so it is a warning
// with its file and field, and the rest of the plant goes on.
public static partial class StartupReport
{
    // Said first, so a log sent with a defect tells which DataRelay wrote it,
    // a start that is refused included.
    public static void WriteVersion(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        Log.Version(logger, DataRelayVersion.Text);
    }

    public static void Write(ILogger logger, EngineStartup startup)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(startup);

        Log.Loaded(logger, startup.Stations.Count, startup.ConfigurationPath);
        foreach (StationLoadError problem in startup.Problems)
        {
            Log.LeftOut(logger, problem.File, problem.Error.Path, problem.Error.Message);
        }
    }

    // Each folder of DataRelay's that others can open, said at every start
    // until it is closed, and never a refusal: an installation that always ran
    // so must not leave the plant stopped after an update.
    public static void WriteOpenFolders(ILogger logger, IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(folders);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string folder in folders)
        {
            if (PrivateFolder.OpenTo(folder) is var (who, commands))
            {
                Log.OpenFolder(logger, folder, who, commands);
            }
        }
    }

    // Where the terminal's commands reach DataRelay, said once at each start.
    public static void WriteChannel(ILogger logger, LocalChannel channel)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(channel);
        Log.Channel(logger, channel.Description);
    }

    // A fresh installation has no accounts. Whoever sits at this machine can
    // create the first one; anyone else needs the code, which is why it goes
    // to the log and nowhere a browser can reach. Without the web (url null)
    // only the local channel answers, and nobody else could use a code. With
    // the accounts missing there is none, and only the channel makes one.
    public static void WriteSetup(ILogger logger, SetupGate gate, string? url, LocalChannel channel)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(channel);

        if (gate.AccountsMissing)
        {
            Log.AccountsMissing(logger);
            return;
        }

        if (gate.Code is not { } code)
        {
            return;
        }

        if (url is null)
        {
            Log.SetupOnChannel(logger, channel.Description);
        }
        else
        {
            Log.SetupNeeded(logger, url, code);
        }
    }

    // Who can reach the studio, and how to know it is really this machine:
    // the fingerprint in the log is what a person compares with the one the
    // browser shows before accepting DataRelay's own certificate.
    public static void WriteNetwork(ILogger logger, string localUrl, HttpsEndpoint? network, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(clock);

        if (network is null)
        {
            Log.LocalOnly(logger, localUrl, NetworkListening.Variable);
            return;
        }

        HttpsCertificate certificate = network.Certificate;
        DateTime until = certificate.Certificate.NotAfter.ToUniversalTime();
        if (certificate.Provided)
        {
            Log.ProvidedCertificate(logger, network.Url, certificate.Fingerprint, until);
            // Only a warning: a nightly restart must not stop the engine
            // because nobody renewed the studio's certificate.
            if (until < clock.GetUtcNow().UtcDateTime)
            {
                Log.ProvidedCertificateExpired(logger, until, HttpsCertificate.CertificateVariable);
            }
        }
        else if (certificate.NotKept is { } why)
        {
            Log.OwnCertificateNotKept(logger, network.Url, certificate.Fingerprint, why);
        }
        else if (certificate.Created)
        {
            Log.OwnCertificateCreated(logger, network.Url, certificate.Fingerprint, until);
        }
        else
        {
            Log.OwnCertificate(logger, network.Url, certificate.Fingerprint, until);
        }
    }

    // Why the process stopped before the engine started, for a service whose
    // console nobody sees.
    public static void WriteRefusal(ILogger logger, string reason)
    {
        ArgumentNullException.ThrowIfNull(logger);

        Log.Refused(logger, reason);
    }

    // A key that will not open, said once with what can be done about it: one
    // whose keeper is out of reach is put right where DataRelay is installed,
    // one out of reach is given access to or brought back, one lost can be
    // started over from. The state is the one read at start, not the seal's of
    // now.
    public static void WriteKey(ILogger logger, DataKeyState state, DataSeal seal, StartOverCode code)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(seal);
        ArgumentNullException.ThrowIfNull(code);

        if (!state.WillNotOpen)
        {
            return;
        }

        if (seal.KeeperUnreachable is { } unreachable)
        {
            Log.KeeperOutOfReach(logger, unreachable);
        }
        else if (state == DataKeyState.OutOfReach)
        {
            Log.KeyOutOfReach(logger, seal.KeyFile ?? "", LostKey.RunningAs, code.Location);
        }
        else
        {
            Log.KeyUnreadable(logger, code.Location);
        }
    }

    // Said at once, so whoever finds the plant stopped after a restart reads
    // in the service's log why and where to unlock it. url is the page's,
    // null without the web. The data folder is named with the command,
    // since the channel is found from it and its default is each account's
    // own: a service's is not the one of the person at the terminal.
    public static void WriteLocked(ILogger logger, LocalChannel channel, string dataDirectory, string? url, HttpsEndpoint? network, StartOverCode code)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(code);

        List<string> places = [$"a terminal on this computer, with DataRelay unlock and {CommandLine.DataVariable} naming {dataDirectory} (the local channel, {channel.Description})"];
        if (url is not null)
        {
            places.Add($"{url} on this computer");
        }

        if (network is not null)
        {
            places.Add($"{network.Url} from another");
        }

        string where = places.Count == 1 ? places[0] : $"{string.Join(", ", places[..^1])} or {places[^1]}";
        Log.KeyLocked(logger, where, code.Location);
    }

    // Where other computers reach the page of a key that is locked or will
    // not open, and how to know it is really this machine.
    public static void WriteKeyPagesOnNetwork(ILogger logger, HttpsEndpoint network)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(network);

        if (network.Certificate.Provided)
        {
            Log.KeyPagesProvidedCertificate(logger, network.Url, network.Certificate.Fingerprint);
        }
        else
        {
            Log.KeyPagesTemporaryCertificate(logger, network.Url, network.Certificate.Fingerprint);
        }
    }

    public static void WriteUnlockNotRecorded(ILogger logger, string reason)
    {
        ArgumentNullException.ThrowIfNull(logger);

        Log.UnlockNotRecorded(logger, reason);
    }

    // A fault nothing foresaw, said where a service's reasons go, before the
    // process ends with the exit code that asks for a restart.
    public static void WriteFault(ILogger logger, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(logger);

        Log.Fault(logger, exception);
    }

    public static void WriteDropped(ILogger logger, IReadOnlyList<string> dropped)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(dropped);

        foreach (string folder in dropped)
        {
            Log.SetAsideDropped(logger, folder, (int)SetAsideFolder.KeptFor.TotalDays);
        }
    }

    // What the start did about a snapshot waiting to be restored.
    public static void WriteRestore(ILogger logger, RestoreOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (outcome == RestoreOutcome.Restored)
        {
            Log.SnapshotRestored(logger);
        }
        else if (outcome == RestoreOutcome.Unreadable)
        {
            Log.SnapshotUnreadable(logger);
        }
        else if (outcome == RestoreOutcome.Discarded)
        {
            Log.SnapshotDiscarded(logger);
        }
    }

    public static void WriteStartingAgain(ILogger logger) => Log.StartingAgain(logger);

    // A dictionary of the aliases that would not open: set aside at the path
    // given, or still where it was when it could not be moved.
    public static void WriteAliasesDictionary(ILogger logger, string? setAside, string dictionary)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (setAside is not null)
        {
            Log.AliasesSetAside(logger, setAside);
        }
        else
        {
            Log.AliasesStuck(logger, dictionary);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(6028, LogLevel.Warning, "Other accounts can open {Folder}, where DataRelay keeps its files: {Who}. They could delete, replace or read what is there. Close it from a command prompt opened as administrator, with: {Commands}")]
        public static partial void OpenFolder(ILogger logger, string folder, string who, string commands);

        [LoggerMessage(6018, LogLevel.Warning, "The dictionary of the logs' aliases would not open, so it was kept at {Path} and a new one begun: aliases in older lines can no longer be told back.")]
        public static partial void AliasesSetAside(ILogger logger, string path);

        [LoggerMessage(6019, LogLevel.Warning, "The dictionary of the logs' aliases at {Path} could not be read, so it stays where it is: the logs still hide the plant's names, but no alias learnt from now on can be told back until it is moved away and DataRelay started again.")]
        public static partial void AliasesStuck(ILogger logger, string path);

        [LoggerMessage(6017, LogLevel.Warning, "DataRelay stopped to start again on the snapshot restored at its first start. A service manager starts it again; started by hand, start it again.")]
        public static partial void StartingAgain(ILogger logger);

        [LoggerMessage(6012, LogLevel.Warning, "A snapshot was restored at this start: the stations, credentials, accounts and DataRelay's own certificates are those it held.")]
        public static partial void SnapshotRestored(ILogger logger);

        [LoggerMessage(6013, LogLevel.Error, "A snapshot is waiting to be restored but will not open, so the data folder stays as it was. Upload it again, or discard it from the page.")]
        public static partial void SnapshotUnreadable(ILogger logger);

        [LoggerMessage(6029, LogLevel.Warning, "The snapshot that waited to be restored was discarded, and the data folder stays as it was: four eyes were turned on after an administrator brought it, and with them only an owner restores one.")]
        public static partial void SnapshotDiscarded(ILogger logger);

        [LoggerMessage(6008, LogLevel.Error, "DataRelay did not start: {Reason}")]
        public static partial void Refused(ILogger logger, string reason);

        [LoggerMessage(6003, LogLevel.Information, "Only this machine can reach the studio, at {Url}. To open it to other computers over HTTPS, set {Variable}.")]
        public static partial void LocalOnly(ILogger logger, string url, string variable);

        [LoggerMessage(6004, LogLevel.Information, "Other computers reach the studio at {Url}, with the certificate provided; SHA-256 fingerprint {Fingerprint}, valid until {Until:u}.")]
        public static partial void ProvidedCertificate(ILogger logger, string url, string fingerprint, DateTime until);

        [LoggerMessage(6005, LogLevel.Warning, "The certificate provided expired on {Until:u}: browsers will warn about it until it is replaced in {Variable}.")]
        public static partial void ProvidedCertificateExpired(ILogger logger, DateTime until, string variable);

        [LoggerMessage(6006, LogLevel.Warning, "Other computers reach the studio at {Url}, with a new certificate DataRelay made for itself. Browsers will warn about it: accept it only if they show the SHA-256 fingerprint {Fingerprint}. Valid until {Until:u}.")]
        public static partial void OwnCertificateCreated(ILogger logger, string url, string fingerprint, DateTime until);

        [LoggerMessage(6033, LogLevel.Warning, "Other computers reach the studio at {Url}, with a certificate made for this start alone, since DataRelay's own could not be read or kept ({Reason}): put that right and restart, or browsers will warn again at every start. SHA-256 fingerprint {Fingerprint}.")]
        public static partial void OwnCertificateNotKept(ILogger logger, string url, string fingerprint, string reason);

        [LoggerMessage(6007, LogLevel.Information, "Other computers reach the studio at {Url}, with DataRelay's own certificate; SHA-256 fingerprint {Fingerprint}, valid until {Until:u}.")]
        public static partial void OwnCertificate(ILogger logger, string url, string fingerprint, DateTime until);

        [LoggerMessage(6002, LogLevel.Warning, "No account exists yet. Open {Url} on this machine to create the first one; from another computer, use the one-time code {Code}.")]
        public static partial void SetupNeeded(ILogger logger, string url, string code);

        [LoggerMessage(6030, LogLevel.Error, "There are stations but no accounts, so this is no new installation: the accounts' file was taken away, or the data folder came back without it. Find out how before going on; to have the accounts back, stop DataRelay and bring that file back, or restore a snapshot. The page makes no account now, on this machine either: only DataRelay setup does, from a terminal opened as administrator here.")]
        public static partial void AccountsMissing(ILogger logger);

        [LoggerMessage(6025, LogLevel.Information, "On this computer, DataRelay also answers on its local channel, {Channel}, open to the account it runs as and to the system's administrators.")]
        public static partial void Channel(ILogger logger, string channel);

        [LoggerMessage(6026, LogLevel.Warning, "No account exists yet. Create the first one on this machine, through the local channel ({Channel}).")]
        public static partial void SetupOnChannel(ILogger logger, string channel);

        [LoggerMessage(6020, LogLevel.Warning, "The key that encrypts what DataRelay keeps is kept under the administrators' passwords: nothing runs until one of them types theirs, on {Where}. Whoever forgot every password puts the key back from a key copy, with the code in {CodeFile}.")]
        public static partial void KeyLocked(ILogger logger, string where, string codeFile);

        [LoggerMessage(6021, LogLevel.Error, "The data key was unlocked, but the audit log could not record it: {Reason}")]
        public static partial void UnlockNotRecorded(ILogger logger, string reason);

        [LoggerMessage(6022, LogLevel.Critical, "DataRelay stopped on a fault nothing foresaw, with exit code 1.")]
        public static partial void Fault(ILogger logger, Exception exception);

        [LoggerMessage(6023, LogLevel.Warning, "Other computers reach the page of the data key at {Url}, with the certificate provided; SHA-256 fingerprint {Fingerprint}.")]
        public static partial void KeyPagesProvidedCertificate(ILogger logger, string url, string fingerprint);

        [LoggerMessage(6024, LogLevel.Warning, "Other computers reach the page of the data key at {Url}, with a certificate made for this start alone, since DataRelay's own opens only under the data key. Browsers will warn about it: accept it only if they show the SHA-256 fingerprint {Fingerprint}.")]
        public static partial void KeyPagesTemporaryCertificate(ILogger logger, string url, string fingerprint);

        [LoggerMessage(6010, LogLevel.Error, "The key that encrypts what DataRelay keeps will not open on this machine or for this account: no station, credential or account can be read or saved. Restore it or the account it belongs to, or put it back from a key copy; failing that, start over, which sets aside everything kept under the key, for only that key opens it again. Both are done on the studio's page on this computer, which asks for the code in {CodeFile}, or from a terminal on this computer with DataRelay key-copy restore or DataRelay start-over, DATARELAY_DATA naming the folder that file is in.")]
        public static partial void KeyUnreadable(ILogger logger, string codeFile);

        [LoggerMessage(6016, LogLevel.Error, "The key that encrypts what DataRelay keeps is at {KeyFile}, but the account {Account} cannot read it: no station, credential or account can be read or saved. Give that account access to the file, or bring back the drive it is on, then restart DataRelay; nothing is lost. Failing that, put it back from a key copy, or start over: on the studio's page on this computer, which asks for the code in {CodeFile}, or from a terminal on this computer with DataRelay key-copy restore or DataRelay start-over, DATARELAY_DATA naming the folder that file is in.")]
        public static partial void KeyOutOfReach(ILogger logger, string keyFile, string account, string codeFile);

        [LoggerMessage(6014, LogLevel.Error, "{Reason} It protects the key that encrypts what DataRelay keeps, so no station, credential or account can be read or saved. Hand it over again where DataRelay is installed (docs/linux-service.md, docs/container.md), then restart DataRelay; nothing is lost.")]
        public static partial void KeeperOutOfReach(ILogger logger, string reason);

        [LoggerMessage(6015, LogLevel.Information, "{Folder} deleted: set aside when DataRelay started over, more than {Days} days ago.")]
        public static partial void SetAsideDropped(ILogger logger, string folder, int days);

        [LoggerMessage(6027, LogLevel.Information, "DataRelay {Version} is starting.")]
        public static partial void Version(ILogger logger, string version);

        [LoggerMessage(6000, LogLevel.Information, "{Count} station(s) ready from {Path}.")]
        public static partial void Loaded(ILogger logger, int count, string path);

        [LoggerMessage(6001, LogLevel.Warning, "{File} left out: {Field}: {Message}")]
        public static partial void LeftOut(ILogger logger, string file, string field, string message);
    }
}
