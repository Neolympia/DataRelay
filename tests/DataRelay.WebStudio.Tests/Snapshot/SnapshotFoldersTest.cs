using System.Security.Cryptography.X509Certificates;
using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Snapshot;
using Xunit;

namespace DataRelay.WebStudio.Tests.Snapshot;

// A data folder laid out as the studio lays it out, under a real data key.
public sealed class SnapshotFoldersTest : IDisposable
{
    private const string Admin = """{"schemaVersion":1,"users":[{"name":"Ada","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}""";
    private const string OperatorOnly = """{"schemaVersion":1,"users":[{"name":"Bob","role":"Operator","grants":[],"passwordHash":"x","stamp":"s"}]}""";

    // What a snapshot takes, by part and path.
    private static readonly (string Part, string Path)[] Taken =
    [
        ("stations", "Line1.sealed"),
        ("drafts", "Line1.sealed"),
        ("four-eyes", "four-eyes.sealed"),
        ("credentials", "credential-LINE1DB.sealed"),
        ("accounts", "users.sealed"),
        ("audit-copy", "target.sealed"),
        ("https", "certificate.pfx"),
        ("protocols", "opcUa/key-password.id"),
        ("protocols", "opcUa/certs/own.der"),
        ("protocols", "opcUa/private/own.pfx"),
        ("protocols", "opcUa/trusted/certs/plc.der"),
        ("protocols", "opcUa/issuer/certs/ca.der"),
    ];

    // What it leaves alone, relative to the data folder, besides the data
    // key itself.
    private static readonly string[] LeftAlone =
    [
        "closed-sessions.sealed",
        "sign-in-locks.sealed",
        "sign-in-places.sealed",
        "start-over-code.txt",
        "audit/2026-11.log",
        "versions/line1.3.sealed",
        "audit-copy/progress.sealed",
        "keys/session.sealed",
        "snapshot/last.sealed",
        "https/other.pfx.saving",
        "https/other.pfx",
        "protocols/opcUa/private/other.pfx.saving",
        "protocols/opcUa/rejected/certs/stranger.der",
        "protocols/opcUa/import/private/staged.pfx",
        "protocols/opcUa/set-aside/20261109-120000/private/old.pfx",
        "protocols/stray.txt",
        "protocols/noProtocol/trusted/certs/plc.der",
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelaySnapshot", Guid.NewGuid().ToString("N"));
    private readonly DataSeal _seal;
    private readonly SnapshotFolders _folders;

    public SnapshotFoldersTest()
    {
        Directory.CreateDirectory(_root);
        _seal = TestSeal.In(_root);
        _folders = new SnapshotFolders(Parts, Accounts);
    }

    private IReadOnlyList<SnapshotPart> Parts =>
        SnapshotPart.In(_root, Path.Combine(_root, "stations"), Path.Combine(_root, "secrets"), Path.Combine(_root, "protocols"), _seal);

    private SealedFolder Accounts => AccessSetup.FolderIn(_root, _seal);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string OnDisk(string part, string path) =>
        Path.Combine(Parts.Single(each => each.Name == part).Folder, path.Replace('/', Path.DirectorySeparatorChar));

    private static void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    // Every file the snapshot takes, and every one it leaves alone, each
    // holding its own path as text; the accounts are a real sealed file.
    private void LayOut(string version)
    {
        Accounts.Write(UserStore.FileName, Encoding.UTF8.GetBytes(Admin));
        foreach ((string part, string path) in Taken.Where(file => file.Part != SnapshotPart.Accounts))
        {
            Put(OnDisk(part, path), $"{version} {path}");
        }

        foreach (string path in LeftAlone)
        {
            Put(Path.Combine(_root, path), $"{version} {path}");
        }
    }

    private static SnapshotContent With(params SnapshotEntry[] files) => new() { MadeAt = DateTimeOffset.UnixEpoch, Computer = "PLANT-PC", Files = files };

    private SnapshotEntry UsersEntry(string users) =>
        new() { Part = SnapshotPart.Accounts, Path = "users.sealed", Content = File.ReadAllBytes(WriteUsers(users)) };

    private string WriteUsers(string users)
    {
        Accounts.Write(UserStore.FileName, Encoding.UTF8.GetBytes(users));
        return Accounts.PathOf(UserStore.FileName);
    }

    private static string UsersOf(params (string Name, Role Role, string Stamp)[] accounts) =>
        $$"""{"schemaVersion":1,"users":[{{string.Join(',', accounts.Select(account => $$"""{"name":"{{account.Name}}","role":"{{account.Role}}","grants":[],"passwordHash":"x","stamp":"{{account.Stamp}}"}"""))}}]}""";

    private IEnumerable<(string Name, string Stamp)> AccountsOnDisk() =>
        UserStore.AccountsIn(Encoding.UTF8.GetString(Accounts.Open(UserStore.FileName).Value!))!.Select(account => (account.Name, account.Stamp));

    // The data folder as a snapshot took it, then as it stands now, each
    // with the accounts given.
    private SnapshotContent ThenAndNow(string then, string now)
    {
        LayOut("then");
        WriteUsers(then);
        SnapshotContent snapshot = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);
        LayOut("now");
        WriteUsers(now);
        return snapshot;
    }

    // An administrator's restore brings back from the snapshot only the
    // accounts below them, and keeps as they are now the owners, the
    // administrators, the auditors, any account of the snapshot named as one
    // of those, where the audit log is copied to, and whether four eyes are
    // on; done twice, it ends the same. An owner's brings back everything.
    // Tried with an owner whose stamp changed since, an administrator and an
    // auditor of each time, an operator of each time, a maintainer only in the
    // snapshot, an integrator only now, and an integrator in the snapshot
    // named as today's administrator in another case. Without it, an
    // administrator's restore would bring back an owner's old password or an
    // administrator removed since, remove an auditor, stop the copy of the log
    // that checks them, or do away with the second person an owner asked for.
    [Fact]
    public void AnAdministratorsRestore_KeepsWhatIsAboveThem()
    {
        SnapshotContent snapshot = ThenAndNow(
            UsersOf(("Ada", Role.Owner, "then"), ("Old", Role.Administrator, "then"), ("Aud", Role.Auditor, "then"), ("Bob", Role.Operator, "then"), ("Max", Role.Maintainer, "then"), ("eve", Role.Integrator, "then")),
            UsersOf(("Ada", Role.Owner, "now"), ("Eve", Role.Administrator, "now"), ("Ivo", Role.Auditor, "now"), ("Bob", Role.Operator, "now"), ("Zed", Role.Integrator, "now")));

        _folders.ReplaceWith(snapshot, Role.Administrator);
        _folders.ReplaceWith(snapshot, Role.Administrator);

        Assert.Equal([("Ada", "now"), ("Eve", "now"), ("Ivo", "now"), ("Bob", "then"), ("Max", "then")], AccountsOnDisk());
        Assert.Equal("now target.sealed", File.ReadAllText(OnDisk("audit-copy", "target.sealed")));
        Assert.Equal("now four-eyes.sealed", File.ReadAllText(OnDisk("four-eyes", "four-eyes.sealed")));
        Assert.Equal("then Line1.sealed", File.ReadAllText(OnDisk("drafts", "Line1.sealed")));
        Assert.Equal("then Line1.sealed", File.ReadAllText(OnDisk("stations", "Line1.sealed")));

        _folders.ReplaceWith(snapshot, Role.Owner);

        Assert.Equal([("Ada", "then"), ("Old", "then"), ("Aud", "then"), ("Bob", "then"), ("Max", "then"), ("eve", "then")], AccountsOnDisk());
        Assert.Equal("then target.sealed", File.ReadAllText(OnDisk("audit-copy", "target.sealed")));
        Assert.Equal("then four-eyes.sealed", File.ReadAllText(OnDisk("four-eyes", "four-eyes.sealed")));
    }

    // What a restore changes is told by name, added, changed or removed, and
    // never by value: a file sealed again with the same content does not count,
    // nor does a language chosen since, and what the restorer does not reach
    // is not told. Tried with a station, a credential, an account and a
    // trusted certificate of each kind, and four eyes an administrator leaves
    // as they are. Risk: a snapshot of today with one station or one password
    // changed inside it, whose entry reads as if nothing had changed.
    [Fact]
    public void WhatARestoreChanges_IsToldByName()
    {
        SealedFolder stations = StationFile.SealedIn(Path.Combine(_root, "stations"), _seal);
        var credentials = new SealedSecrets(Path.Combine(_root, "secrets"), _seal);
        void Save(string time, string own)
        {
            stations.Write("same", "{}"u8.ToArray());
            stations.Write("line", Encoding.UTF8.GetBytes(time));
            credentials.Save("PRESS", TestCredential.Of("secret of " + time));
            Put(OnDisk("protocols", "opcUa/trusted/certs/plc.der"), time);
            Put(OnDisk("protocols", $"opcUa/trusted/certs/{own}.der"), own);
            Put(OnDisk("four-eyes", "four-eyes.sealed"), time);
        }

        Save("then", "old");
        WriteUsers(UsersOf(("Ada", Role.Owner, "then"), ("Bob", Role.Operator, "then"), ("Max", Role.Maintainer, "s")));
        SnapshotContent snapshot = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);
        Save("then", "old");
        WriteUsers(UsersOf(("Ada", Role.Owner, "then"), ("Bob", Role.Operator, "then"), ("Max", Role.Maintainer, "s")).Replace("\"name\":\"Max\"", "\"name\":\"Max\",\"language\":\"it\"", StringComparison.Ordinal));
        Assert.Equal("nothing differs from what was there", _folders.Differences(snapshot, Role.Owner));

        File.Delete(OnDisk("protocols", "opcUa/trusted/certs/old.der"));
        Save("now", "new");
        WriteUsers(UsersOf(("Ada", Role.Owner, "now"), ("Bob", Role.Operator, "now"), ("Eve", Role.Operator, "now")));

        const string Common = "changed station \"line\"; changed credential \"credential-PRESS\"; added protocol file \"opcUa/trusted/certs/old.der\"; changed protocol file \"opcUa/trusted/certs/plc.der\"; removed protocol file \"opcUa/trusted/certs/new.der\"; added account \"Max\"; changed account ";
        Assert.Equal(Common + "\"Bob\"; removed account \"Eve\"", _folders.Differences(snapshot, Role.Administrator));
        Assert.Equal(Common.Replace("; changed credential", "; changed four eyes switch \"four-eyes\"; changed credential", StringComparison.Ordinal) + "\"Ada\", \"Bob\"; removed account \"Eve\"", _folders.Differences(snapshot, Role.Owner));

        File.WriteAllBytes(Accounts.PathOf(UserStore.FileName), [1, 2, 3]);
        Assert.EndsWith("; the accounts of before would not open", _folders.Differences(snapshot, Role.Administrator), StringComparison.Ordinal);
    }

    // The API keys that work after a restore and did not before are told, each
    // by its id and its account; those that go on working are not, nor those
    // the restorer does not reach. Tried with one kept, one revoked since, one
    // of a service removed since, and one of an account above the restorer's.
    // Risk: a key taken away because it had leaked opens DataRelay again, and
    // nothing says it has to be revoked once more.
    [Fact]
    public void ARestoreThatBringsKeysBack_NamesThem()
    {
        static UserAccount Service(string name, Role role, params string[] keys) =>
            new(name, role, [], null, "s", Keys: [.. keys.Select(id => new ApiKey(id, "hash of " + id, "label", DateTimeOffset.UnixEpoch))]);
        var owner = new UserAccount("Ada", Role.Owner, [], "hash", "s");
        void Save(params UserAccount[] services) => WriteUsers(Encoding.UTF8.GetString(UserStore.FileOf([owner, .. services])));
        Save(Service("MES", Role.Observer, "kept", "leaked"), Service("Gone", Role.Observer, "old"), Service("Auditing", Role.Auditor, "above"));
        SnapshotContent snapshot = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);
        Assert.Equal("nothing differs from what was there", _folders.Differences(snapshot, Role.Owner));

        Save(Service("MES", Role.Observer, "kept", "new"), Service("Auditing", Role.Auditor));

        const string Back = "; API keys that did not work before and do now: leaked of \"MES\", old of \"Gone\"";
        Assert.EndsWith(Back, _folders.Differences(snapshot, Role.Administrator), StringComparison.Ordinal);
        Assert.EndsWith(Back + ", above of \"Auditing\"", _folders.Differences(snapshot, Role.Owner), StringComparison.Ordinal);
    }

    // Where the audit log is copied to is told by its value, before and after,
    // to an owner's restore, the only one that changes it, with the
    // certificates the server is trusted by. Tried with another server, with
    // the same one, with none before, and with another certificate alone. Risk:
    // a restore that sends the log elsewhere, or trusts another server in its
    // place, whose entry says only that a file changed.
    [Fact]
    public void ARestoreThatMovesTheAuditCopy_NamesBothServers()
    {
        SealedFolder copy = AuditCopySetup.FolderIn(_root, _seal);
        LayOut("then");
        var settings = new AuditCopySettings(copy);
        settings.Save(new AuditCopyTarget("old.plant", 6514, null));
        SnapshotContent snapshot = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);

        Assert.Equal("nothing differs from what was there", _folders.Differences(snapshot, Role.Owner));
        settings.Save(new AuditCopyTarget("new.plant", 6515, null));
        Assert.Contains("the audit log is copied to \"old.plant:6514\", before to \"new.plant:6515\"", _folders.Differences(snapshot, Role.Owner), StringComparison.Ordinal);
        Assert.DoesNotContain("plant:", _folders.Differences(snapshot, Role.Administrator), StringComparison.Ordinal);
        settings.Save(null);
        Assert.Contains("the audit log is copied to \"old.plant:6514\", before to no server", _folders.Differences(snapshot, Role.Owner), StringComparison.Ordinal);
        using X509Certificate2 company = TestCertificates.Company();
        settings.Save(new AuditCopyTarget("old.plant", 6514, company.ExportCertificatePem()));
        Assert.Contains("the audit log is copied to \"old.plant:6514\", before to \"old.plant:6514\", trusting ", _folders.Differences(snapshot, Role.Owner), StringComparison.Ordinal);
    }

    // Which server, database and login a credential opens is told before and
    // after when a restore changes them, and never its password; with only the
    // password changed, the name alone. Risk: a restore that points a station
    // at another database, whose entry reads as a password put back.
    [Fact]
    public void ARestoreThatMovesACredential_NamesBothDatabases()
    {
        var credentials = new SealedSecrets(Path.Combine(_root, "secrets"), _seal);
        void Save(string server, string password) =>
            credentials.Save("PRESS", new Credential(EngineSetup.Catalog.Providers[0].Name, new Secret($"Server={server};Database=Line;User ID=relay;Password={password}")));
        WriteUsers(Admin);
        Save("old", "a password");
        SnapshotContent snapshot = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);

        Save("old", "another password");
        Assert.Equal("changed credential \"credential-PRESS\"", _folders.Differences(snapshot, Role.Administrator));
        Save("new", "a password");
        Assert.Equal(
            "changed credential \"credential-PRESS\" (now server \"old\", database \"Line\", login \"relay\"; before server \"new\", database \"Line\", login \"relay\")",
            _folders.Differences(snapshot, Role.Administrator));
    }

    // A part of the data folder that cannot be compared is said to be so, and
    // every other is told all the same, whatever the folder weighs in all:
    // tried with one file larger than a whole snapshot may be. Risk: whoever restores hiding what changes behind
    // stations made large on purpose.
    [Fact]
    public void APartThatCannotBeCompared_LeavesTheOthersTold()
    {
        SnapshotContent snapshot = ThenAndNow(Admin, Admin);
        using (FileStream large = File.Create(OnDisk("stations", "Line1.sealed")))
        {
            large.SetLength(InstallationSnapshot.MaxFileBytes + 1L);
        }

        string told = _folders.Differences(snapshot, Role.Owner);

        Assert.StartsWith("what it changes of each station is not known, since a file of now is too large to be compared; ", told, StringComparison.Ordinal);
        Assert.Contains("changed credential \"credential-LINE1DB\"", told, StringComparison.Ordinal);
    }

    // The files are taken up to as many bytes as a snapshot can bring back,
    // and past that the taking is refused before the file that goes past is
    // read: it is held open by another program here, so reading it would say
    // so instead. Risk: a data folder grown by gigabytes read whole into the
    // memory of the process the stations run in.
    [Fact]
    public void FilesPastTheLimit_AreRefusedBeforeTheyAreRead()
    {
        LayOut("now");
        long all = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch).Files.Sum(file => (long)file.Content.Length);
        Assert.Equal(all, _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch, all).Files.Sum(file => (long)file.Content.Length));

        string large = OnDisk("stations", "Line1.sealed");
        File.WriteAllBytes(large, new byte[all + 1]);
        using var held = new FileStream(large, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Throws<SnapshotTooLargeException>(() => _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch, all));
    }

    // A restore that keeps some accounts of now, and finds them unreadable,
    // touches nothing: tried with an administrator's restore over a users
    // file altered on disk. Going on would drop the owners of now, or bring
    // back those of the snapshot.
    [Fact]
    public void ARestoreThatCannotReadTheAccountsItKeeps_TouchesNothing()
    {
        SnapshotContent snapshot = ThenAndNow(Admin, Admin);
        File.WriteAllBytes(Accounts.PathOf(UserStore.FileName), [1, 2, 3]);

        Assert.Throws<InvalidDataException>(() => _folders.ReplaceWith(snapshot, Role.Administrator));

        Assert.Equal("now Line1.sealed", File.ReadAllText(OnDisk("stations", "Line1.sealed")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Accounts.PathOf(UserStore.FileName)));
    }

    // A snapshot takes exactly the files its parts name - stations, who saved
    // and approved each, whether four eyes are on, credentials, the accounts,
    // the syslog target, the HTTPS certificate, the engine's own keys with the
    // mark of their password, and the PLCs and issuers it trusts - with the
    // bytes on the disk, and leaves out the data key, the sessions' state, the
    // start-over code, the audit log and its copy's progress, the stations'
    // versions, the snapshots' own records, a key half saved, any file of the
    // HTTPS folder but its one certificate (a half-saved one, a second one),
    // the certificates OPC UA rejected, staged or set aside in its folder, and
    // a file of the protocols' folder that no protocol's folder holds. One
    // more file taken could carry the key, bring back closed sessions or
    // restore half a file; one fewer would be lost at a restore.
    [Fact]
    public void ASnapshot_TakesWhatItsPartsName_AndNothingElse()
    {
        LayOut("now");

        SnapshotContent content = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);

        Assert.Equal(Taken.Order(), content.Files.Select(file => (file.Part, file.Path)).Order());
        foreach (SnapshotEntry file in content.Files)
        {
            Assert.Equal(File.ReadAllBytes(OnDisk(file.Part, file.Path)), file.Content);
        }
    }

    // Putting a snapshot back leaves every part as the snapshot holds it:
    // its files with their bytes, what it does not hold gone, and the files
    // it leaves out untouched; done twice, it ends the same. A file kept from
    // after the snapshot would run beside what was restored, and a second
    // pass that changed anything could not finish a start cut short.
    [Fact]
    public void PuttingASnapshotBack_LeavesEveryPartAsItHeldIt()
    {
        LayOut("then");
        byte[] key = File.ReadAllBytes(_seal.KeyFile!);
        SnapshotContent then = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);
        LayOut("now");
        Put(OnDisk("stations", "Line2.sealed"), "added since");
        Put(OnDisk("protocols", "opcUa/trusted/certs/new-plc.der"), "added since");

        _folders.ReplaceWith(then, Role.Owner);
        _folders.ReplaceWith(then, Role.Owner);

        Assert.Equal(then.Files.Select(file => (file.Part, file.Path)).Order(), _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch).Files.Select(file => (file.Part, file.Path)).Order());
        foreach (SnapshotEntry file in then.Files)
        {
            Assert.Equal(file.Content, File.ReadAllBytes(OnDisk(file.Part, file.Path)));
        }

        foreach (string path in LeftAlone)
        {
            Assert.Equal($"now {path}", File.ReadAllText(Path.Combine(_root, path)));
        }

        Assert.Equal(key, File.ReadAllBytes(_seal.KeyFile!));
    }

    // A file whose name differs from the snapshot's only in case ends with
    // the snapshot's name and bytes, on every file system: tried with Line1
    // on the disk and line1 in the snapshot. Where case is told apart, the old
    // Line1 left in place would run beside the restored line1.
    [Fact]
    public void AFileOfAnotherCase_GivesWayToTheSnapshots()
    {
        Put(OnDisk("stations", "Line1.sealed"), "before");
        SnapshotContent content = With(UsersEntry(Admin), new SnapshotEntry { Part = "stations", Path = "line1.sealed", Content = [7] });

        _folders.ReplaceWith(content, Role.Owner);

        Assert.Equal(["line1.sealed"], Directory.GetFiles(Path.Combine(_root, "stations")).Select(Path.GetFileName));
        Assert.Equal([7], File.ReadAllBytes(OnDisk("stations", "line1.sealed")));
    }

    // A snapshot is accepted only with accounts that open under this key and
    // hold an owner, the one role that manages every other, every file in a
    // part that takes it, once whatever its case, on a plain path inside the
    // part's folder, in a subfolder only where the part reaches into them.
    // Tried with each rule broken alone - no accounts, accounts without an
    // owner, two of one name, accounts that do not open, an unknown part, a
    // path the part does not take (the data key), a subfolder of the stations,
    // a step out, a rooted path, a backslash, an empty step, and the same file
    // twice in another case, and a file without content - beside the snapshot
    // that passes. Any of them would lock everybody out, write outside the data
    // folder, leave a file no restore removes, or stop a restore half way.
    [Fact]
    public void OnlyASnapshotThatCanBePutBack_IsAccepted()
    {
        SnapshotEntry admin = UsersEntry(Admin);
        SnapshotEntry station = new() { Part = "stations", Path = "Line1.sealed", Content = [1] };

        Assert.True(_folders.CanBeRestored(With(admin, station)));
        Assert.False(_folders.CanBeRestored(With(station)));
        Assert.False(_folders.CanBeRestored(With(UsersEntry(OperatorOnly), station)));
        Assert.False(_folders.CanBeRestored(With(UsersEntry(UsersOf(("Ada", Role.Owner, "s"), ("ada", Role.Operator, "s"))), station)));
        Assert.False(_folders.CanBeRestored(With(new SnapshotEntry { Part = SnapshotPart.Accounts, Path = "users.sealed", Content = Encoding.UTF8.GetBytes(Admin) })));

        string[] wrongPaths = ["../Line1.sealed", "/Line1.sealed", "C:/Line1.sealed", "sub\\Line1.sealed", "a//b.sealed", "./Line1.sealed"];
        foreach (SnapshotEntry wrong in wrongPaths.Select(path => new SnapshotEntry { Part = "protocols", Path = "opcUa/trusted/" + path, Content = [1] })
            .Concat(wrongPaths.Select(path => new SnapshotEntry { Part = "stations", Path = path, Content = [1] }))
            .Append(new SnapshotEntry { Part = "elsewhere", Path = "Line1.sealed", Content = [1] })
            .Append(new SnapshotEntry { Part = "credentials", Path = "data.key", Content = [1] })
            .Append(new SnapshotEntry { Part = "stations", Path = "sub/Line2.sealed", Content = [1] })
            .Append(new SnapshotEntry { Part = "stations", Path = "Line3.sealed", Content = null! })
            .Append(new SnapshotEntry { Part = "stations", Path = "LINE1.sealed", Content = [1] }))
        {
            Assert.False(_folders.CanBeRestored(With(admin, station, wrong)), $"{wrong.Part} {wrong.Path}");
        }
    }

    // A snapshot whose files this computer cannot all hold under their names is
    // refused before it waits for a start, and the try leaves nothing behind:
    // tried with a file that is another's folder, in both orders, a name longer
    // than a file system takes, a file where the installation has a folder and,
    // on Windows, names it refuses, gives to a device or shortens; one with
    // plain names, some in folders, passes. Risk: a snapshot accepted that stops
    // half way at the start, and again at each start after it, with every
    // station down until somebody deletes a file by hand.
    [Fact]
    public void ASnapshotWhoseFilesCannotAllBeWritten_IsRefused()
    {
        string trial = Path.Combine(_root, "snapshot", "trial");
        Directory.CreateDirectory(OnDisk("protocols", "opcUa/trusted/certs"));
        string[][] wrong =
        [
            ["opcUa/trusted/a", "opcUa/trusted/a/b"],
            ["opcUa/trusted/a/b", "opcUa/trusted/a"],
            ["opcUa/trusted/" + new string('a', 300)],
            ["opcUa/trusted/certs"],
            .. OperatingSystem.IsWindows() ? new string[][] { ["opcUa/trusted/a?b"], ["opcUa/trusted/NUL"], ["opcUa/trusted/plc."] } : [],
        ];

        Assert.All(wrong, paths => Assert.False(_folders.CanBeWritten(Holding(paths), trial), string.Join(' ', paths)));
        Assert.True(_folders.CanBeWritten(Holding("opcUa/trusted/certs/plc.der", "opcUa/trusted/plc.der"), trial));
        Assert.False(Directory.Exists(trial));

        static SnapshotContent Holding(params string[] paths) =>
            With([.. paths.Select(path => new SnapshotEntry { Part = SnapshotPart.Protocols, Path = path, Content = [1] })]);
    }

    // Putting a snapshot back holds the same rules itself and touches nothing
    // when one is broken: tried with a protocol's file whose path steps out of the
    // data folder, beside a station already on the disk. A caller that did
    // not ask first would otherwise write wherever the path pointed.
    [Fact]
    public void PuttingBackASnapshotThatBreaksARule_TouchesNothing()
    {
        Put(OnDisk("stations", "Line1.sealed"), "before");
        SnapshotContent content = With(
            UsersEntry(Admin),
            new SnapshotEntry { Part = "protocols", Path = "opcUa/trusted/../../../escaped.der", Content = [1] });

        Assert.Throws<InvalidDataException>(() => _folders.ReplaceWith(content, Role.Owner));

        Assert.False(File.Exists(Path.Combine(_root, "escaped.der")));
        Assert.Equal("before", File.ReadAllText(OnDisk("stations", "Line1.sealed")));
    }

    // A file the snapshot takes that is there but will not be read stops the
    // snapshot and is named, rather than being left out: tried with a station
    // held open by another stream. Left out, a restore of that snapshot would
    // remove the file.
    [Fact]
    public void AFileThatWillNotBeRead_StopsTheSnapshot()
    {
        LayOut("now");
        string station = OnDisk("stations", "Line1.sealed");
        using (new FileStream(station, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            SnapshotUnreadableException refused = Assert.Throws<SnapshotUnreadableException>(() => _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch));
            Assert.Equal(station, refused.File);
        }

        Assert.Contains(_folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch).Files, file => file.Path == "Line1.sealed");
    }

    // The stamp opens no file and follows every file a snapshot takes: it
    // is computed with a station held open by another stream, and changes
    // when that station is written again and when a protocol's file goes. The page
    // asks for it often, and a reader holding a file would make a save
    // moving a new file over it fail on Windows.
    [Fact]
    public void TheStamp_OpensNoFile_AndFollowsTheFiles()
    {
        LayOut("now");
        string station = OnDisk("stations", "Line1.sealed");

        string first;
        using (new FileStream(station, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            first = _folders.Stamp();
        }

        Assert.Equal(first, _folders.Stamp());
        File.WriteAllText(station, "a station written again, longer");
        string second = _folders.Stamp();
        Assert.NotEqual(first, second);
        File.Delete(OnDisk("protocols", "opcUa/certs/own.der"));
        Assert.NotEqual(second, _folders.Stamp());
    }

    // The summary names the stations and credentials by their files, counts
    // the accounts inside the sealed users file and the protocols' files, and
    // says whether four eyes, a syslog target and the HTTPS certificate came
    // along, with nothing of any file's content: tried on the laid-out folder.
    // A summary that showed a value would put it in the audit log, copied to
    // syslog.
    [Fact]
    public void TheSummary_GivesNamesAndCounts()
    {
        LayOut("now");

        SnapshotSummary summary = _folders.Summarize(_folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch));

        Assert.Equal(["Line1"], summary.Stations);
        Assert.Equal(["LINE1DB"], summary.Credentials);
        Assert.Equal(1, summary.Accounts);
        Assert.True(summary.CopiesAuditLog);
        Assert.True(summary.FourEyes);
        Assert.True(summary.HttpsCertificate);
        Assert.Equal(5, summary.ProtocolFiles);
        Assert.Equal("PLANT-PC", summary.Computer);
        Assert.DoesNotContain("now", summary.Detail(), StringComparison.Ordinal);
    }

    // The summary of a snapshot that holds no accounts, no syslog target, no
    // HTTPS certificate and no protocol's file says so: no accounts counted, the
    // two flags false and no protocol's file, with no error. A summary that
    // failed, or claimed a part the snapshot lacks, would tell whoever is
    // about to restore it, and the audit log, something that is not in it.
    [Fact]
    public void TheSummary_OfASnapshotWithOnlyStations_SaysTheRestIsAbsent()
    {
        SnapshotSummary summary = _folders.Summarize(With(new SnapshotEntry { Part = "stations", Path = "Line1.sealed", Content = [1] }));

        Assert.Equal(["Line1"], summary.Stations);
        Assert.Equal(0, summary.Accounts);
        Assert.False(summary.CopiesAuditLog);
        Assert.False(summary.FourEyes);
        Assert.False(summary.HttpsCertificate);
        Assert.Equal(0, summary.ProtocolFiles);
    }

    // A list of files with a missing element, or an element with no path, is
    // not a snapshot that can be put back, and is told so rather than failing:
    // the format's rule against nulls does not reach a list's elements. A
    // restore that threw instead of refusing would stop at the first
    // malformed file a hand-made snapshot holds.
    [Fact]
    public void ANullEntry_OrAnEntryWithoutAPath_IsRefusedWithoutFailing()
    {
        SnapshotEntry admin = UsersEntry(Admin);

        Assert.False(_folders.CanBeRestored(With(admin, null!)));
        Assert.False(_folders.CanBeRestored(With(admin, new SnapshotEntry { Part = "stations", Path = null!, Content = [1] })));
    }

    // A step of a path that begins with a backslash or a colon is not plain,
    // any more than one that holds them further on: a station named
    // ":Line1.sealed" in the snapshot is refused, and so is "sub/:Line1.sealed"
    // of a protocol. A system that reads such a name as a drive or a stream
    // would write somewhere the part never meant to reach.
    [Theory]
    [InlineData("stations", ":Line1.sealed")]
    [InlineData("stations", "\\Line1.sealed")]
    [InlineData("protocols", "opcUa/trusted/certs/:plc.der")]
    public void AStepBeginningWithABackslashOrAColon_IsNotPlain(string part, string path)
    {
        SnapshotEntry admin = UsersEntry(Admin);

        Assert.False(_folders.CanBeRestored(With(admin, new SnapshotEntry { Part = part, Path = path, Content = [1] })));
    }

    // A part takes the files of its own folder only, unless it reaches into
    // subfolders: a sealed file in a subfolder of the stations or of the
    // credentials is left out of the snapshot and of its stamp. Taken, a
    // restore would refuse it and the snapshot could never be put back.
    [Fact]
    public void AFileInASubfolderOfAPartThatKeepsToItsFolder_IsNotTaken()
    {
        LayOut("now");
        Put(Path.Combine(_root, "stations", "sub", "Line2.sealed"), "deep");
        Put(Path.Combine(_root, "secrets", "sub", "credential-DEEP.sealed"), "deep");

        SnapshotContent content = _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch);

        Assert.Equal(Taken.Order(), content.Files.Select(file => (file.Part, file.Path)).Order());
    }

    // A part's folder that exists but cannot be listed stops the snapshot and
    // is named, instead of being taken for empty: tried with a file in the
    // place of the stations' folder, which Windows refuses to list with an
    // I/O error (other systems say no such folder, which is another case).
    // Left out, a restore of that snapshot would remove the stations.
    [Fact]
    public void AFolderThatCannotBeListed_StopsTheSnapshot()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Only Windows reports a file standing for a folder as an I/O error.");
        string stations = Path.Combine(_root, "stations");
        File.WriteAllText(stations, "not a folder");

        SnapshotUnreadableException refused = Assert.Throws<SnapshotUnreadableException>(() => _folders.Collect("PLANT-PC", DateTimeOffset.UnixEpoch));

        Assert.Equal(stations, refused.File);
    }
}
