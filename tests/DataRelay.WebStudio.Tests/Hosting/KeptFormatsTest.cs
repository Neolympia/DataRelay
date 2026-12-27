using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// What DataRelay keeps on disk, read from files it did not write: the sealed
// and password-protected samples come from another implementation (Node's
// crypto) under the key below, and the rest is sealed here. A round trip
// through the product alone would pass whatever the format became.
public sealed class KeptFormatsTest : IDisposable
{
    private const string Password = "a long enough secret";

    private const string SealedStation = "oKCgoKCgoKCgoKCgOh1Cz/sCixfZLAq0VCgmNV7M";
    private const string SealedSnapshot = "RGF0YVJlbGF5IHNuYXBzaG90IDEKoKCgoKCgoKCgoKCgk9mwNRV0Yyz+4vG54FoE5l6TD4LaoQ+pm2ussN0NxoP0ibTXh7kZIzM+dQhSJCZdWJhIG+0Z9KtiASfTRcoIl4x1xuMajZS7PxbCFkvr4uyaIGutMeduxiuDWO476p/LFn+XhU1LPWyk2P/IUgM0lokekaRPGf8rJkFGkfVZjm30/83pIh7uzvArnMKrmkfrwJBi4WgCY2Kuopqc0Iz4";
    private const string SnapshotUnderPassword = "RGF0YVJlbGF5IHNuYXBzaG90IHVuZGVyIGEgcGFzc3dvcmQgMQqwsLCwsLCwsLCwsLCwsLCwoKCgoKCgoKCgoKCgBNeXlVeSMji48m5yoBGkMgoX4EMRKnVyGV5TzYMTkMFZwDsgWxSC0R//Z4+qK/M2nzjJFFX4N9+zQ6g/fYwgFAjVWQd/UghSbybaGrg8/4wfBJ5jAkowUyzQqGjlLfzLq2uQ6A54t1UcHkj+vApD/oDNzAU3HRJxEkczDFmRnlk7UEiAWHag+eKDmEFrW0ysMHt5S88kav70eCnIKZROJn9KqI6hio4Ob3bN9XwPAKOLaxwBKNGosMP2Ku2S+vQc9/gMlISuxD9aRl5HnV5wXQ==";
    private const string KeyCopyUnderPassword = "RGF0YVJlbGF5IGtleSBjb3B5IDEKsLCwsLCwsLCwsLCwsLCwsKCgoKCgoKCgoKCgoOJ3Dr9v3hhQQ9KDcZ0ai15Od5YhR0ofFGh3Kqjubu2mJqUJAkWhNGanRt00FpZNiQ==";
    private const string KeyUnderPasswords = "RGF0YVJlbGF5IGtleSBzbG90cyAyCnsiU2xvdHMiOlt7IlRhZyI6IjIyN0Q3RUUwQTRDRjE5RUFEN0JGNzNCQURENjRBNkFGQTgwRTUwRjU4QTdCQjZDQzE2NDVEOTU1N0E3ODQyMzEiLCJTZWFsZWQiOiJSR0YwWVZKbGJHRjVJR3RsZVNCemJHOTBJREVLc0xDd3NMQ3dzTEN3c0xDd3NMQ3dzS0Nnb0tDZ29LQ2dvS0Nnb0wyZ1B0Vmc1WXFidGlheGNUeklKY0ZPZDVZaFIwb2ZGR2gzS3FqdWJ1Mm1KcVVKQWtXaE5HYW5SdDAwRnBaTmlYTEtZczBQIn1dfQ==";

    private static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(value => (byte)value)];

    private static readonly DateTimeOffset At = new(2026, 11, 25, 8, 0, 0, TimeSpan.Zero);

    private readonly string _data = Directory.CreateTempSubdirectory("datarelay-formats-").FullName;

    public KeptFormatsTest()
    {
        Directory.CreateDirectory(Path.Combine(_data, "secrets"));
        File.WriteAllBytes(Path.Combine(_data, "secrets", DataSeal.KeyFileName), Key);
    }

    private DataSeal Seal => TestSeal.In(_data);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_data, recursive: true);

    // A sealed file is nonce, tag and AES-256-GCM content, tied to
    // "DataRelay", its kind and its name in upper case; a key is named by its
    // hash, and a password is drawn from it by HKDF. A change to any of them
    // would leave an installed DataRelay unable to open its own data.
    [Fact]
    public void ASealedFile_AndWhatIsDrawnFromTheKey_AreAsTheyWere()
    {
        Assert.Equal("{}"u8.ToArray(), DataSeal.UnsealWith(Key, Convert.FromBase64String(SealedStation), "DataRelay station LINE1"));
        Assert.Equal("BAA958534A057A44757657F473601E699919E0368D4D3853EC07742F082A8D42", DataSeal.IdOf(Key));
        Assert.Equal("zvN9TgWVM6DVshomSo8Dg5oe8Rj4M5r8Xo193STCHFc=", DataSeal.PasswordWith(Key, "https").Reveal());
    }

    // Every kind of sealed file stands in its folder under its extension and
    // is sealed for its kind. A kind or folder renamed would hide from the
    // next start every file already kept.
    [Fact]
    public void EveryKindOfSealedFile_HasItsFolderAndItsPurpose()
    {
        (string Folder, string Kind)[] expected =
        [
            ("stations", "station"), (Path.Combine("stations", "online"), "online station"), ("versions", "station version"), ("drafts", "station draft"), ("", "four eyes"), ("secrets", "credential"), ("", "access"), ("audit-copy", "audit copy"),
            ("snapshot", "snapshot"), ("keys", "session-key"), ("", "log-aliases"),
        ];
        IReadOnlyList<SealedFolder> kept = StudioSeal.KeptIn(Path.Combine(_data, "stations"), Path.Combine(_data, "secrets"), _data, Seal);

        Assert.Equal(expected.Length, kept.Count);
        foreach (((string folder, string kind), SealedFolder actual) in expected.Zip(kept))
        {
            Assert.Equal(Path.Combine(_data, folder, "one.sealed"), actual.PathOf("one"));
            Assert.Equal("value"u8.ToArray(), actual.UnsealUnder(Key, "one", Sealed("value", $"DataRelay {kind} ONE")));
        }
    }

    // An accounts file with a person and a service account reads with its
    // role, grants, language, choice of a still page, password hash and API
    // key. Read otherwise, people could not sign in after an update, or would
    // with other powers.
    [Fact]
    public async Task TheAccounts_AreReadAsTheyWereKept()
    {
        Keep("users.sealed", "DataRelay access USERS", """
            {"schemaVersion":1,"users":[
              {"name":"Mario","role":"Operator","grants":["TakeSnapshots"],"passwordHash":"pbkdf2-sha256$1000$wMDAwMDAwMDAwMDAwMDAwA==$R0A0zDnPJ1RctnCFRtvS1Gd5AfO3rB7blaPa8AAisLg=","stamp":"s1","language":"it","still":true},
              {"name":"MES","role":"Observer","grants":[],"stamp":"s2","keys":[{"id":"0a1b","hash":"BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD","label":"line","created":"2026-11-25T08:00:00+00:00"}]}]}
            """);
        using var audit = new AuditLog(AuditLog.DirectoryIn(_data), Seal, TimeProvider.System);
        using UserStore users = await UserStore.OpenAsync(AccessSetup.FolderIn(_data, Seal), audit, CheapHashing.Iterations, Ct);

        UserAccount? mario = users.SignIn("mario", Password);
        Assert.NotNull(mario);
        Assert.Equal(Role.Operator, mario.Role);
        Assert.Equal([Grant.TakeSnapshots], mario.Grants);
        Assert.Equal("it", mario.Language);
        Assert.True(mario.Still);
        Assert.Equal("MES", users.Authenticate("drk_0a1b_abc")?.User.Name);
    }

    // A station's version holds its text and how it came to run, in a file
    // named by the station's id and the version's number. Read otherwise, an
    // update would hide every version kept before it. One that lacks a part
    // does not open, rather than give somebody an empty text to apply.
    [Fact]
    public void AVersion_IsReadAsItWasKept()
    {
        Keep("versions/line1.3.sealed", "DataRelay station version LINE1.3", """{"Origin":{"At":"2026-11-25T08:00:00+00:00","By":"Mario","Reason":"Scrap","From":1,"ApprovedBy":"Anna"},"Text":"{}"}""");
        Keep("versions/line1.2.sealed", "DataRelay station version LINE1.2", """{"Origin":{"At":"2026-11-25T08:00:00+00:00","By":"Mario","Reason":"Scrap","From":null,"ApprovedBy":null}}""");
        var versions = new VersionFolder(_data, Seal);

        Assert.Equal(new StationVersion(new VersionOrigin(At, "Mario", "Scrap", 1, "Anna"), "{}"), versions.Open("line1", 3).Version);
        Assert.Equal((SealedState.Unreadable, null as StationVersion), versions.Open("line1", 2));
    }

    // Who saved a station's file, who approved it and which text that was,
    // and four eyes turned on, read as written. Read otherwise, an update
    // would ask for every approval again, or take the second person away.
    [Fact]
    public void ADraftsApproval_AndFourEyes_AreReadAsTheyWereKept()
    {
        Keep("drafts/line1.sealed", "DataRelay station draft LINE1", """{"Stamp":"ab","SavedBy":["Mario"],"ByKey":true,"Approval":{"By":"Anna","At":"2026-11-25T08:00:00+00:00"}}""");
        Keep("drafts/line2.sealed", "DataRelay station draft LINE2", """{"Stamp":"ab","Approval":null}""");
        Keep("four-eyes.sealed", "DataRelay four eyes FOUR-EYES", "on");
        var drafts = new DraftFolder(_data, Seal);

        DraftRecord? draft = drafts.Read("line1");

        Assert.Equal(("ab", new Approval("Anna", At)), (draft?.Stamp, draft?.Approval));
        Assert.Equal(["Mario"], draft!.SavedBy);
        Assert.True(draft.ByKey);
        Assert.Null(drafts.Read("line2"));
        Assert.True(new FourEyesSwitch(_data, Seal).On);
    }

    // A credential file holds the provider and the connection. Read
    // otherwise, every station would lose its database at an update.
    [Fact]
    public void ACredential_IsReadAsItWasKept()
    {
        Keep("secrets/credential-LINE3.sealed", "DataRelay credential CREDENTIAL-LINE3", """{"Provider":"sqlServer","Connection":"Server=x"}""");

        Credential? credential = new SealedSecrets(Path.Combine(_data, "secrets"), Seal).Open("line3").Value;

        Assert.Equal(("sqlServer", "Server=x"), (credential?.Provider, credential?.Connection.Reveal()));
    }

    // An audit line is base64 of a sealed {"entry","hash"} whose hash is the
    // SHA-256 of the entry's text, chained by "previous" from sixty-four
    // zeros. A format read otherwise would show years of log as tampered
    // with, or an altered one as whole.
    [Fact]
    public async Task TheAuditLog_IsReadAsItWasKept()
    {
        string first = Entry(1, new string('0', 64));
        string second = Entry(2, HashOf(first));
        Directory.CreateDirectory(Path.Combine(_data, "audit"));
        await File.WriteAllTextAsync(Path.Combine(_data, "audit", "audit-2026-11.sealed"), Line(first) + Line(second), Ct);
        using var audit = new AuditLog(AuditLog.DirectoryIn(_data), Seal, TimeProvider.System);

        AuditVerification verification = await audit.VerifyAsync(Ct);

        Assert.True(verification.Intact);
        Assert.True(verification.FromOrigin);
        Assert.Equal(2, verification.Entries);
        AuditEntry newest = (await audit.FindPageAsync(new AuditQuery { Limit = 1 }, Ct)).Entries[0].Entry;
        Assert.Equal((2, AuditAction.StationSaved, "Line1", "Mario"), (newest.Sequence, newest.Action, newest.Target, newest.Actor.Name));
    }

    // The sessions closed, the sign-in locks and the places each account signed
    // in from survive in their files as written. Read otherwise, an update
    // would reopen closed sessions, let a locked-out guesser go on, or shut
    // out an owner a guesser keeps locked.
    [Fact]
    public void ClosedSessionsLocksAndPlaces_AreReadAsTheyWereKept()
    {
        var clock = new ManualClock();
        string later = clock.GetUtcNow().AddMinutes(5).ToString("O");
        Keep("closed-sessions.sealed", "DataRelay access CLOSED-SESSIONS", $$$"""{"closedBefore":"0001-01-01T00:00:00+00:00","sessions":{"abc":{"account":"Mario","expires":"{{{later}}}"}} }""");
        Keep("sign-in-locks.sealed", "DataRelay access SIGN-IN-LOCKS", $$$"""{"address:10.0.0.7":{"forgottenAt":"{{{later}}}","lockedUntil":"{{{later}}}"},"name:Mario":{"forgottenAt":"{{{later}}}","lockedUntil":"{{{later}}}"},"both:10.0.0.9\nAnna":{"forgottenAt":"{{{later}}}","lockedUntil":"{{{later}}}"}}""");
        Keep("sign-in-places.sealed", "DataRelay access SIGN-IN-PLACES", $$$"""{"Mario":{"10.0.0.6":"{{{later}}}"}}""");
        SealedFolder folder = AccessSetup.FolderIn(_data, Seal);

        var sessions = new ClosedSessions(clock, folder);
        Assert.True(sessions.IsClosed("abc", clock.GetUtcNow()));
        Assert.False(sessions.IsClosed("other", clock.GetUtcNow()));
        var throttle = new SignInThrottle(clock, folder);
        Assert.Equal(TimeSpan.FromMinutes(5), throttle.LockedFor("10.0.0.7", "nobody"));
        Assert.Equal(TimeSpan.FromMinutes(5), throttle.LockedFor("10.0.0.8", "mario"));
        Assert.Null(throttle.LockedFor("10.0.0.6", "mario"));
        Assert.Equal(TimeSpan.FromMinutes(5), throttle.LockedFor("10.0.0.9", "anna"));
        Assert.Null(throttle.LockedFor("10.0.0.8", "nobody"));
    }

    // Where the audit log is copied to, and how far it got, read as written.
    // Read otherwise, the copy would stop, or start again, at an update.
    [Fact]
    public void TheAuditCopy_IsReadAsItWasKept()
    {
        Keep("audit-copy/target.sealed", "DataRelay audit copy TARGET", """{"Host":"syslog.plant","Port":6514,"TrustedCertificates":null}""");
        Keep("audit-copy/progress.sealed", "DataRelay audit copy PROGRESS", """{"Destination":"syslog.plant:6514","Sequence":42,"Interrupted":true,"Newest":{"Sequence":43,"Hash":"ab"}}""");
        SealedFolder folder = AuditCopySetup.FolderIn(_data, Seal);

        var target = new AuditCopySettings(folder).Current;

        Assert.Equal(new AuditCopyTarget("syslog.plant", 6514, null), target);
        Assert.Equal(new AuditCopyProgress.Mark(42, Interrupted: true, new AuditCopyProgress.Sent(43, "ab")), new AuditCopyProgress(folder).Read(target!));
    }

    // A value's alias is drawn from the data key alone, and the dictionary is
    // a list of values. An alias drawn otherwise would leave the logs of
    // before unreadable.
    [Fact]
    public void AnAlias_IsTheSameAndToldBack()
    {
        Keep("log-aliases.sealed", "DataRelay log-aliases LOG-ALIASES", """["Line 3"]""");
        var aliases = new LogAliases();

        Assert.True(aliases.Begin(Seal, LogAliases.SealedIn(_data, Seal)));

        Assert.Equal("alias-651e0f78", aliases.AliasOf("line 3"));
        Assert.Equal("alias-651e0f78 (Line 3)", aliases.Tell("alias-651e0f78").Text);
    }

    // A session key is XML sealed whole. Read otherwise, an update would
    // sign everybody out.
    [Fact]
    public void ASessionKey_IsReadAsItWasKept()
    {
        Keep("keys/key-1.sealed", "DataRelay session-key KEY-1", "<key id=\"1\" />");

        Assert.Equal("1", Assert.Single(new SessionKeyRing(SessionKeyRing.FolderIn(_data, Seal)).GetAllElements()).Attribute("id")?.Value);
    }

    // A snapshot file reads with the data key, and with its password at the
    // full cost: its header, its layers and the names of its content are
    // those it was made with. Read otherwise, a snapshot kept for the day the
    // computer breaks would not restore.
    [Fact]
    public void ASnapshot_IsReadAsItWasMade()
    {
        var snapshots = new SnapshotFile(Seal, SnapshotFile.Password);

        foreach (SnapshotContent content in new[]
        {
            snapshots.Read(Convert.FromBase64String(SealedSnapshot), null),
            snapshots.Read(Convert.FromBase64String(SnapshotUnderPassword), new Secret(Password)),
        })
        {
            Assert.Equal((At, "PLANT-PC"), (content.MadeAt, content.Computer));
            SnapshotEntry entry = Assert.Single(content.Files);
            Assert.Equal(("credentials", "credential-LINE3.sealed"), (entry.Part, entry.Path));
            Assert.Equal("AQID", Convert.ToBase64String(entry.Content));
        }
    }

    // A snapshot waiting for the next start, and the record of the last one
    // made, are read as written. Read otherwise, a restore asked for before
    // an update would be lost at the start that should do it.
    [Fact]
    public void AWaitingSnapshot_AndTheLastOne_AreReadAsTheyWereKept()
    {
        Keep("snapshot/pending.sealed", "DataRelay snapshot PENDING", """
            {"Content":{"MadeAt":"2026-11-25T08:00:00+00:00","Computer":"PLANT-PC","Files":[{"Part":"credentials","Path":"a.sealed","Content":"AQID"}]},"By":"Mario","Restorer":"Administrator","At":"2026-11-25T08:00:00+00:00"}
            """);
        Keep("snapshot/last.sealed", "DataRelay snapshot LAST", """{"At":"2026-11-25T08:00:00+00:00","Stamp":"stamp"}""");
        SealedFolder folder = SnapshotPlace.SealedIn(_data, Seal);

        PendingRestore.Waiting? waiting = new PendingRestore(folder).Read().Snapshot;

        Assert.Equal(("Mario", Role.Administrator, At, "PLANT-PC"), (waiting?.By, waiting?.Restorer, waiting?.At, waiting?.Content.Computer));
        Assert.Equal("a.sealed", Assert.Single(waiting!.Content.Files).Path);
        Assert.Equal(new LastSnapshot.Made(At, "stamp"), new LastSnapshot(folder).Read());
    }

    // A key copy opens under its password at the full cost, and the record
    // of the last one made reads as written. Read otherwise, the one copy of
    // the data key would not give it back.
    [Fact]
    public void AKeyCopy_IsReadAsItWasMade()
    {
        Directory.CreateDirectory(Path.Combine(_data, "key-copy"));
        File.WriteAllText(Path.Combine(_data, "key-copy", "last-copy.json"), """{"At":"2026-11-25T08:00:00+00:00","DataKey":"AB"}""");

        Assert.Equal(Key, new KeyCopyFile(KeyCopyFile.Password).Read(Convert.FromBase64String(KeyCopyUnderPassword), new Secret(Password)));
        Assert.Equal(new LastKeyCopy.Copy(At, "AB"), LastKeyCopy.In(_data).Read());
    }

    // The data key under the administrators' passwords opens with one of
    // them at the full cost, and a slot is found by its name with the key.
    // Read otherwise, a locked plant would not start again.
    [Fact]
    public void TheKeyUnderPasswords_IsReadAsItWasKept()
    {
        byte[] file = Convert.FromBase64String(KeyUnderPasswords);

        Assert.Equal(Key, new KeySlots().Open(file, "Mario", new Secret(Password))?.Key);
        Assert.True(KeySlots.Has(file, DataSeal.KeyWith(Key, KeySlots.NamesUse), "Mario"));
        Assert.Equal(1, KeySlots.Count(file));
    }

    private void Keep(string file, string purpose, string text)
    {
        string path = Path.Combine(_data, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Sealed(text, purpose));
    }

    private static byte[] Sealed(string text, string purpose)
    {
        byte[] value = Encoding.UTF8.GetBytes(text);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] content = new byte[value.Length];
        using var aes = new AesGcm(Key, tag.Length);
        aes.Encrypt(nonce, value, content, tag, Encoding.UTF8.GetBytes(purpose));
        return [.. nonce, .. tag, .. content];
    }

    private static string Entry(int sequence, string previous) =>
        $$"""{"sequence":{{sequence}},"time":"2026-11-25T08:00:00+00:00","action":"StationSaved","actor":{"name":"Mario","via":"session","address":"127.0.0.1"},"target":"Line1","previous":"{{previous}}"}""";

    private static string HashOf(string entry) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(entry)));

    private static string Line(string entry) =>
        Convert.ToBase64String(Sealed($$"""{"entry":{{entry}},"hash":"{{HashOf(entry)}}"}""", "DataRelay audit AUDIT-2026-11")) + "\n";
}
