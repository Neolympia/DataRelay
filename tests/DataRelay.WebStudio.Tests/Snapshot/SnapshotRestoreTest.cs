using System.Text;
using System.Text.Json.Nodes;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Snapshot;

// A start with a snapshot waiting, on real folders under a real data key.
public sealed class SnapshotRestoreTest : IDisposable
{
    private const string Users = """{"schemaVersion":1,"users":[{"name":"Ada","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayRestore", Guid.NewGuid().ToString("N"));
    private readonly DataSeal _seal;
    private readonly StationFolder _stations;
    private readonly SealedSecrets _credentials;
    private readonly SnapshotPlace _place;
    private IReadOnlyCollection<string>? _slotsOf;
    private bool _slotsPutBack;

    public SnapshotRestoreTest()
    {
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        string secrets = Path.Combine(_root, "secrets");
        _seal = new DataSeal(secrets, new PlainKeyKeeper(), stations);
        _stations = new StationFolder(stations, _seal);
        _credentials = new SealedSecrets(secrets, _seal);
        _place = new SnapshotPlace(_root, stations, Path.Combine(_root, "protocols"), _seal);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private SealedFolder Access => AccessSetup.FolderIn(_root, _seal);

    private string UsersFile => Access.PathOf(UserStore.FileName);

    private AuditLog NewLog() => new(Path.Combine(_root, "audit"), _seal, TimeProvider.System);

    private Task<RestoreOutcome> StartAsync() => SnapshotRestore.ApplyPendingAsync(_place, NewLog, Slots(on: false), TimeProvider.System, Ct);

    private RestoredSlots Slots(bool on) => new(on, names =>
    {
        _slotsOf = names;
        return () => _slotsPutBack = true;
    });

    private SealedFolder Online => StationFile.OnlineSealedIn(Path.Combine(_root, "stations"), _seal);

    // The data folder as it stood when the snapshot was taken: one station,
    // applied, one credential, the accounts.
    private async Task<SnapshotContent> SnapshotAsync()
    {
        await _stations.WriteAsync("restored", "{\"name\":\"Restored\"}", Ct);
        Online.Write("restored", "{\"name\":\"Applied\"}"u8.ToArray());
        _credentials.Save("RESTOREDDB", TestCredential.Of("the old password"));
        Access.Write(UserStore.FileName, Encoding.UTF8.GetBytes(Users));
        SnapshotContent content = _place.Folders.Collect("OLD-PC", DateTimeOffset.UnixEpoch);

        _stations.Delete("restored");
        Online.Delete("restored");
        Online.Write("before", "{}"u8.ToArray());
        _credentials.Remove("RESTOREDDB");
        await _stations.WriteAsync("before", "{\"name\":\"Before\"}", Ct);
        _credentials.Save("BEFOREDB", TestCredential.Of("the password before"));
        Access.Write(UserStore.FileName, Encoding.UTF8.GetBytes("before"));
        return content;
    }

    // A restore leaves the data key's slots only to the administrators and
    // owners it leaves as they are: there now, with the same password. Tried
    // with an owner unchanged, one whose password the restore puts back, one
    // it demotes, one it brings back and one it removes. Risk: a slot left to
    // somebody the restore took the power from, who would go on unlocking the
    // plant with a password no account has any more.
    [Fact]
    public async Task ARestore_LeavesTheKeysSlots_OnlyToAdministratorsItLeavesAsTheyAre()
    {
        static byte[] Accounts(params (string Name, string Role, string Hash)[] accounts) => Encoding.UTF8.GetBytes(
            "{\"schemaVersion\":1,\"users\":[" + string.Join(',', accounts.Select(account =>
                $$"""{"name":"{{account.Name}}","role":"{{account.Role}}","grants":[],"passwordHash":"{{account.Hash}}","stamp":"s"}""")) + "]}");
        Access.Write(UserStore.FileName, Accounts(("Ada", "Owner", "x"), ("Mario", "Administrator", "then"), ("Lino", "Integrator", "x"), ("Back", "Owner", "x")));
        SnapshotContent content = _place.Folders.Collect("OLD-PC", DateTimeOffset.UnixEpoch);
        Access.Write(UserStore.FileName, Accounts(("Ada", "Owner", "x"), ("Mario", "Administrator", "now"), ("Lino", "Administrator", "x"), ("Gone", "Administrator", "x")));
        _place.Pending.Put(content, "Ada", Role.Owner, DateTimeOffset.UnixEpoch);

        Assert.Equal(RestoreOutcome.Restored, await StartAsync());

        Assert.Equal(["Ada"], _slotsOf);
    }

    // A start replaces the data folder with what the snapshot holds: its
    // stations, what was applied of them, credentials and accounts are there,
    // those of after it are gone, nothing stays waiting, and the folder then
    // counts as matching the last snapshot. A station or credential of after
    // left behind would keep running on a configuration nobody restored.
    [Fact]
    public async Task AStart_ReplacesEverythingWithTheSnapshot()
    {
        SnapshotContent content = await SnapshotAsync();
        _place.Pending.Put(content, "Ada", Role.Owner, DateTimeOffset.UnixEpoch);

        Assert.Equal(RestoreOutcome.Restored, await StartAsync());

        Assert.Equal(["restored"], _stations.Ids());
        Assert.Equal("{\"name\":\"Restored\"}", await _stations.ReadAsync("restored", Ct));
        Assert.Equal(["restored"], Online.Names());
        Assert.Equal("{\"name\":\"Applied\"}"u8.ToArray(), Online.Open("restored").Value);
        Assert.Equal(["RESTOREDDB"], _credentials.Names());
        Assert.Equal("the old password", _credentials.Open("RESTOREDDB").Value!.Connection.Reveal());
        Assert.Equal(Users, Encoding.UTF8.GetString(Access.Open(UserStore.FileName).Value!));
        Assert.Equal(SealedState.Absent, _place.Pending.Read().State);
        Assert.Equal(_place.Folders.Stamp(), _place.Last.Read()!.Stamp);
    }

    // A restore closes every session signed in before it, of whatever
    // account, and none signed in after. The accounts come back with their
    // stamps of before the snapshot: a session ended since by a new password
    // or a role taken away would otherwise be valid again.
    [Fact]
    public async Task ARestore_ClosesTheSessionsOfBefore()
    {
        DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);

        Assert.Equal(RestoreOutcome.Restored, await StartAsync());

        var closed = new ClosedSessions(TimeProvider.System, Access);
        Assert.True(closed.IsClosed("any", before));
        Assert.False(closed.IsClosed("any", DateTimeOffset.UtcNow.AddMinutes(1)));
    }

    // The log says who asked, with their role, what came in and what it added
    // or took away, by name, and never a
    // value: at a start nobody is signed in, so without the name the entry
    // would not say who replaced the data folder, nor without the role what
    // it could reach; a value in it would be copied to the syslog
    // server.
    [Fact]
    public async Task TheLog_NamesWhoAskedAndNoValue()
    {
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);

        await StartAsync();

        using AuditLog log = NewLog();
        AuditEntry entry = Assert.Single(await log.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.SnapshotRestored);
        Assert.Contains("Ada, as Owner,", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("OLD-PC", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("1 credential(s) (\"RESTOREDDB\")", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("; added station \"restored\"; removed station \"before\"; added online station \"restored\"", entry.Detail, StringComparison.Ordinal);
        foreach (string file in Directory.GetFiles(Path.Combine(_root, "audit"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("the old password", await File.ReadAllTextAsync(file, Ct), StringComparison.Ordinal);
        }
    }

    // A snapshot an administrator put aside is discarded at the start when
    // four eyes were turned on meanwhile, with an entry that says why, and the
    // data folder stays as it is; an owner's is restored all the same. Risk: a
    // restore brought just before the second person was asked for, which would
    // put online what nobody approved.
    [Theory]
    [InlineData(Role.Administrator, RestoreOutcome.Discarded, "before")]
    [InlineData(Role.Owner, RestoreOutcome.Restored, "restored")]
    public async Task WithFourEyesTurnedOnMeanwhile_OnlyAnOwnersSnapshotIsRestored(Role restorer, RestoreOutcome outcome, string station)
    {
        _place.Pending.Put(await SnapshotAsync(), "Ada", restorer, DateTimeOffset.UnixEpoch);
        _place.FourEyes.Set(true);

        Assert.Equal(outcome, await StartAsync());

        Assert.Equal([station], _stations.Ids());
        Assert.Equal(SealedState.Absent, _place.Pending.Read().State);
        using AuditLog log = NewLog();
        Assert.Contains(await log.FindAsync(new AuditQuery(), Ct), entry =>
            entry.Action == (outcome == RestoreOutcome.Restored ? AuditAction.SnapshotRestored : AuditAction.SnapshotRestoreCancelled)
            && entry.Detail!.Contains("Ada", StringComparison.Ordinal));
    }

    // With nothing waiting a start touches nothing and does not even open the
    // log, which could be out of reach: a plant must not stop over a restore
    // nobody asked for.
    [Fact]
    public async Task NothingWaiting_TouchesNothing()
    {
        await _stations.WriteAsync("before", "{}", Ct);

        RestoreOutcome outcome = await SnapshotRestore.ApplyPendingAsync(_place, () => throw new InvalidOperationException("Opened the log."), Slots(on: true), TimeProvider.System, Ct);

        Assert.Equal(RestoreOutcome.NothingWaiting, outcome);
        Assert.Equal(["before"], _stations.Ids());
    }

    // A waiting snapshot that will not open leaves the data folder as it is,
    // and stays there to be discarded: tried with a file altered on disk.
    // Going on as if nothing waited would hide that a restore somebody asked
    // for did not happen.
    [Fact]
    public async Task AWaitingSnapshotThatWillNotOpen_LeavesTheDataFolder()
    {
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        string file = Path.Combine(SnapshotPlace.FolderIn(_root), PendingRestore.Name + DataSeal.Extension);
        byte[] bytes = await File.ReadAllBytesAsync(file, Ct);
        bytes[^1] ^= 0x40;
        await File.WriteAllBytesAsync(file, bytes, Ct);

        Assert.Equal(RestoreOutcome.Unreadable, await StartAsync());

        Assert.Equal(["before"], _stations.Ids());
        Assert.Equal(SealedState.Unreadable, _place.Pending.Read().State);
    }

    // A waiting snapshot another program holds for a moment is waited for and
    // restored; one that stays out of reach stops the start and touches
    // nothing. Risk: a restore cut short, whose file an antivirus holds at the
    // next start, taken for one that does not open: the snapshot's stations
    // would run with the credentials of before.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingSnapshotHeldByAnother_IsWaitedFor_OrStopsTheStart(bool letGo)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Elsewhere an open file can be read by others.");
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        using var held = new FileStream(Path.Combine(SnapshotPlace.FolderIn(_root), PendingRestore.Name + DataSeal.Extension), FileMode.Open, FileAccess.Read, FileShare.None);

        Task<RestoreOutcome> start = StartAsync();
        if (letGo)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), Ct);
            await held.DisposeAsync();
            Assert.Equal(RestoreOutcome.Restored, await start);
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => start);
        }

        Assert.Equal([letGo ? "restored" : "before"], _stations.Ids());
    }

    // The entry says whose key passwords stay, when the key is under them, and
    // that they all do when no account keeps its own; nothing when it is not.
    // Risk: an administrator refused at the next unlocking, with nothing
    // anywhere that says a restore took their slot.
    [Theory]
    [InlineData(true, "x", "; key passwords stay only to \"Ada\", or to everybody if none of these has one")]
    [InlineData(true, "now", "; every key password stays until an administrator signs in, since no account keeps its own")]
    [InlineData(false, "x", null)]
    public async Task TheLog_SaysWhoseKeyPasswordsStay(bool on, string hash, string? said)
    {
        SnapshotContent content = await SnapshotAsync();
        Access.Write(UserStore.FileName, Encoding.UTF8.GetBytes(Users.Replace("\"x\"", $"\"{hash}\"", StringComparison.Ordinal)));
        _place.Pending.Put(content, "Ada", Role.Owner, DateTimeOffset.UnixEpoch);

        await SnapshotRestore.ApplyPendingAsync(_place, NewLog, Slots(on), TimeProvider.System, Ct);

        using AuditLog log = NewLog();
        string detail = Assert.Single(await log.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.SnapshotRestored).Detail!;
        if (said is null)
        {
            Assert.DoesNotContain("key password", detail, StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith(said, detail, StringComparison.Ordinal);
        }
    }

    // A waiting snapshot that does not say the role of whoever asked for it
    // will not be read, and the data folder stays as it is: tried with one
    // whose role was taken out of its file. Taken for a restore of
    // everything, it would bring back owners and administrators nobody of
    // that rank asked for.
    [Fact]
    public async Task AWaitingSnapshotWithoutTheRestorersRole_IsUnreadable()
    {
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        SealedFolder kept = SnapshotPlace.SealedIn(_root, _seal);
        JsonObject waiting = JsonNode.Parse(kept.Open(PendingRestore.Name).Value!)!.AsObject();
        Assert.True(waiting.Remove("Restorer"));
        kept.Write(PendingRestore.Name, Encoding.UTF8.GetBytes(waiting.ToJsonString()));

        Assert.Equal(RestoreOutcome.Unreadable, await StartAsync());

        Assert.Equal(["before"], _stations.Ids());
    }

    // A restore stopped before it reached the accounts puts the data key's
    // slots back as they were, and one stopped after leaves them as the restore
    // wants them: tried with a folder standing where a station's file goes, and
    // where the HTTPS certificate goes. Risk: an administrator of now, whose
    // account is still there, unable to unlock the start that would do the
    // restore again.
    [Theory]
    [InlineData("stations/restored.sealed", true)]
    [InlineData("https/certificate.pfx", false)]
    public async Task ARestoreCutShort_PutsTheSlotsBack_WhileTheAccountsAreTheOnesOfBefore(string blocked, bool putBack)
    {
        Directory.CreateDirectory(Path.Combine(_root, "https"));
        await File.WriteAllTextAsync(Path.Combine(_root, "https", "certificate.pfx"), "own", Ct);
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        File.Delete(Path.Combine(_root, blocked));
        Directory.CreateDirectory(Path.Combine(_root, blocked));

        await Assert.ThrowsAnyAsync<Exception>(StartAsync);

        Assert.NotNull(_slotsOf);
        Assert.Equal(putBack, _slotsPutBack);
    }

    // A start cut short keeps the snapshot waiting, says so in the log, and the
    // next start does the whole of it: the fault here is the users file standing
    // in for a folder, reached after the stations were replaced. Discarding the
    // snapshot first would leave a mix of old and new for good.
    [Fact]
    public async Task AStartCutShort_IsDoneOverByTheNext()
    {
        _place.Pending.Put(await SnapshotAsync(), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        File.Delete(UsersFile);
        Directory.CreateDirectory(UsersFile);

        await Assert.ThrowsAnyAsync<Exception>(StartAsync);

        Assert.Equal(SealedState.Sealed, _place.Pending.Read().State);
        using (AuditLog log = NewLog())
        {
            Assert.Contains(await log.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.ChangeFailed);
        }

        Directory.Delete(UsersFile);
        Assert.Equal(RestoreOutcome.Restored, await StartAsync());
        Assert.Equal(["restored"], _stations.Ids());
        Assert.Equal(Users, Encoding.UTF8.GetString(Access.Open(UserStore.FileName).Value!));
    }
}
