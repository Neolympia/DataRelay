using System.Globalization;
using System.Net;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class SignInThrottleTest : IDisposable
{
    private static readonly IPAddress Guesser = IPAddress.Parse("10.0.0.66");
    private static readonly IPAddress Colleague = IPAddress.Parse("10.0.0.7");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-throttle-").FullName;
    private readonly ManualClock _clock = new();
    private readonly SignInThrottle _throttle;

    public SignInThrottleTest() => _throttle = new SignInThrottle(_clock, Folder);

    private SealedFolder Folder => AccessSetup.FolderIn(_directory, TestSeal.In(_directory));

    private string File => Folder.PathOf(SignInThrottle.FileName);

    // On disk the file shows nothing of who was guessed at nor from where: a
    // copy of the disk names no account and no address. Tried with one wrong
    // password for Mario from 10.0.0.66.
    [Fact]
    public void File_HoldsNoNameOrAddressInClear()
    {
        _throttle.Failed(Guesser.ToString(), "Mario");

        string bytes = Encoding.Latin1.GetString(System.IO.File.ReadAllBytes(File));
        Assert.DoesNotContain("Mario", bytes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Guesser.ToString(), bytes, StringComparison.Ordinal);
    }

    // An address is shut only when its failures reach the allowed number; one
    // less leaves it open. A limit that triggers early locks out people who
    // mistype a password once or twice.
    [Fact]
    public void FewerFailuresThanAllowed_LeaveTheAddressOpen()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress - 1);

        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // The guesser is shut out for every name, and for as long as the lock
    // lasts. Risk: a lock that covers one name only, or lets go early, leaves
    // the same address free to guess every other account.
    [Fact]
    public void TooManyFailuresFromAnAddress_ShutThatAddress()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress);

        Assert.Equal(SignInThrottle.LockTime, _throttle.LockedFor(Guesser.ToString(), "luigi"));
        _clock.Advance(SignInThrottle.LockTime);
        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // The point of counting by address: somebody guessing Mario's password
    // does not keep Mario out.
    [Fact]
    public void AddressShut_LeavesTheSameNameOpenFromElsewhere()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress);

        Assert.Null(_throttle.LockedFor(Colleague.ToString(), "mario"));
    }

    // Guessing spread over many machines still meets the name's own limit.
    // Risk: a guesser who changes address at every try never reaches a limit
    // counted by address alone.
    [Fact]
    public void ManyAddressesAgainstOneName_ShutTheName()
    {
        for (int machine = 1; machine <= SignInThrottle.AllowedForName; machine++)
        {
            _throttle.Failed(IPAddress.Parse($"10.1.0.{machine}").ToString(), "mario");
        }

        Assert.NotNull(_throttle.LockedFor(Colleague.ToString(), "mario"));
        Assert.Null(_throttle.LockedFor(Colleague.ToString(), "luigi"));
    }

    // Failures older than the counting window are forgotten, so only attempts
    // close together add up to a lock. Otherwise slow, occasional mistakes
    // over weeks would eventually lock an address for good.
    [Fact]
    public void FailuresOutsideTheWindow_DoNotAddUp()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress - 1);
        _clock.Advance(SignInThrottle.Window + TimeSpan.FromSeconds(1));
        Fail(Guesser, "mario", 1);

        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // Signing in with an account of your own must not wipe your address's
    // count, or a guesser with one could carry on forever.
    [Fact]
    public void Success_DoesNotClearTheAddressCount()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress - 1);
        _throttle.Succeeded("guesser");
        Fail(Guesser, "mario", 1);

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // A lock outlives a restart of the service, or a crash. Risk: a guesser who
    // is shut out gets a fresh count by making the service restart.
    [Fact]
    public void Locks_SurviveARestart()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress);

        var restarted = new SignInThrottle(_clock, Folder);

        Assert.Equal(SignInThrottle.LockTime, restarted.LockedFor(Guesser.ToString(), "someone"));
    }

    // A lock file that cannot be read is treated as empty: the throttle
    // starts with no locks instead of failing or refusing every sign-in.
    // Otherwise a damaged file would stop everybody from signing in until
    // someone repaired it by hand. Tried with a file that will not open and
    // with one that opens to no JSON.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DamagedFile_StartsAfreshRatherThanLockingEverybodyOut(bool opens)
    {
        Folder.Write(SignInThrottle.FileName, Encoding.UTF8.GetBytes("{ this is not json"));
        if (!opens)
        {
            System.IO.File.WriteAllText(File, "{ this is not json");
        }

        var restarted = new SignInThrottle(_clock, Folder);

        Assert.Null(restarted.LockedFor(Guesser.ToString(), "mario"));
    }

    // IPv4 seen through an IPv6 socket counts as the same machine as the plain
    // IPv4 address. Risk: a guesser gets two counts, one for each form of the
    // same address.
    [Fact]
    public void MappedAddress_CountsAsTheSameMachine()
    {
        Fail(Guesser.MapToIPv6(), "mario", SignInThrottle.AllowedFromAddress);

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // Over the local channel each system account counts as an origin of its
    // own: wrong passwords from one user of the machine lock that user out,
    // not another one typing commands on the same channel.
    [Fact]
    public void OnTheChannel_EachAccountIsAnOriginOfItsOwn()
    {
        for (int attempt = 0; attempt < SignInThrottle.AllowedFromAddress; attempt++)
        {
            _throttle.Failed(@"local channel, PLANT\guesser", $"name{attempt}");
        }

        Assert.NotNull(_throttle.LockedFor(@"local channel, PLANT\guesser", "luigi"));
        Assert.Null(_throttle.LockedFor(@"local channel, PLANT\operator", "luigi"));
    }

    // The records a throttle that was running left in its file: for each key a
    // record's failures and the time its lock ends, as the throttle keeps them.
    private SignInThrottle Seeded(IEnumerable<(string Key, DateTimeOffset[] Failures, DateTimeOffset LockedUntil)> records)
    {
        string json = "{" + string.Join(",", records.Select(record =>
            $"\"{record.Key}\":{{\"failures\":[{string.Join(",", record.Failures.Select(at => $"\"{at.ToString("O", CultureInfo.InvariantCulture)}\""))}],\"lockedUntil\":\"{record.LockedUntil.ToString("O", CultureInfo.InvariantCulture)}\"}}")) + "}";
        Folder.Write(SignInThrottle.FileName, Encoding.UTF8.GetBytes(json));
        return new SignInThrottle(_clock, Folder);
    }

    // Records that make a table of exactly MaxTracked keys, the oldest one
    // being the locked name "victim" (its last failure 16 minutes ago); the
    // others, ordinary names with a failure a minute old, take the table to
    // fullSize. Any more are as the test adds them.
    private IEnumerable<(string Key, DateTimeOffset[] Failures, DateTimeOffset LockedUntil)> Table(int fullSize, params (string Key, DateTimeOffset[] Failures, DateTimeOffset LockedUntil)[] others)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        yield return ("name:victim", [now - TimeSpan.FromMinutes(20), now - TimeSpan.FromMinutes(16)], now + TimeSpan.FromMinutes(10));
        foreach ((string, DateTimeOffset[], DateTimeOffset) other in others)
        {
            yield return other;
        }

        for (int each = 1 + others.Length; each < fullSize; each++)
        {
            yield return ($"name:ordinary{each}", [now - TimeSpan.FromMinutes(1)], DateTimeOffset.MinValue);
        }
    }

    // A success clears the failures counted for its name, and the clearing is
    // kept on disk: one fewer than the name's limit from as many addresses, a
    // success, a restart and one more wrong password leave the name open. If
    // the file kept the count the success cleared, a restart would give back
    // failures the person had been forgiven, and shut a name that was only
    // mistyped.
    [Fact]
    public void ASuccess_ClearsTheNamesFailures_AlsoOnDisk()
    {
        for (int machine = 1; machine < SignInThrottle.AllowedForName; machine++)
        {
            _throttle.Failed($"10.1.0.{machine}", "mario");
        }

        _throttle.Succeeded("mario");
        var restarted = new SignInThrottle(_clock, Folder);
        restarted.Failed("10.1.1.1", "mario");

        Assert.Null(restarted.LockedFor("10.1.2.1", "mario"));
        Assert.Null(_throttle.LockedFor("10.1.2.1", "mario"));
    }

    // The failures counted for a key are forgotten when it locks, so once the
    // lock has run out one more wrong password counts as the first, not as the
    // fourth: tried with an address locked by three, the lock's whole time
    // passed, and one more failure. Otherwise a person back from a lock would
    // be shut again by their first mistake.
    [Fact]
    public void AfterALock_TheCountStartsAgain()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress);
        _clock.Advance(SignInThrottle.LockTime);

        Fail(Guesser, "mario", 1);

        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // A failure exactly as old as the window still counts, and only one older
    // is forgotten: one fewer than the limit, the window passing to the
    // instant, and one more failure shut the address. An edge that forgot a
    // failure a moment early would let a guesser who waits that long try again
    // with a fresh count.
    [Fact]
    public void AFailureExactlyAsOldAsTheWindow_StillCounts()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedFromAddress - 1);
        _clock.Advance(SignInThrottle.Window);

        Fail(Guesser, "mario", 1);

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // A record is dropped from the file only when it is idle, that is when its
    // lock has ended and every one of its failures is older than the window:
    // one old failure beside a fresh one keeps it. Tried with one failure, ten
    // minutes later a second, ten minutes later still another origin's
    // failure (which writes the file), a restart, and then as many failures
    // as the limit less one: the fresh failure kept on disk adds to them and
    // shuts the address. A record dropped for its old failure would forget
    // the fresh one and give a guesser a count of zero after each restart.
    [Fact]
    public void ARecordWithOneOldFailureAndOneFresh_IsKeptOnDisk()
    {
        Fail(Guesser, "mario", 1);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Fail(Guesser, "mario", 1);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Fail(Colleague, "luigi", 1);

        var restarted = new SignInThrottle(_clock, Folder);
        for (int attempt = 0; attempt < SignInThrottle.AllowedFromAddress - 1; attempt++)
        {
            restarted.Failed(Guesser.ToString(), "mario");
        }

        Assert.NotNull(restarted.LockedFor(Guesser.ToString(), "someone"));
    }

    // The table of what is being counted holds MaxTracked keys at most: when a
    // new key comes to a full table the key last seen longest ago goes, so a
    // flood of invented names grows nothing without end. Tried with a table of
    // exactly that size, whose oldest key is a name locked since 16 minutes
    // ago, with a locked name that has no failure and an address already
    // counted among the others, and a failure from that address for a new name:
    // the oldest goes, the others stay. A table that never dropped would grow
    // without bound; one that dropped the newest would forget the locks just
    // made.
    [Fact]
    public void ANewKeyOnAFullTable_DropsTheOldest()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        SignInThrottle full = Seeded(Table(10_000, ("name:lockedOnly", [], now + TimeSpan.FromMinutes(5)), ("address:10.9.9.9", [now - TimeSpan.FromMinutes(1)], DateTimeOffset.MinValue)));

        full.Failed("10.9.9.9", "newcomer");

        Assert.Null(full.LockedFor("10.8.8.8", "victim"));
        Assert.NotNull(full.LockedFor("10.8.8.8", "lockedOnly"));
    }

    // Below MaxTracked nothing is dropped: with room for the address and the
    // name of a new failure, the oldest key keeps its lock. Dropping early
    // would free a locked name before its time.
    [Fact]
    public void ANewKeyWithRoomLeft_DropsNothing()
    {
        SignInThrottle roomy = Seeded(Table(9_998));

        roomy.Failed("10.9.9.9", "newcomer");

        Assert.NotNull(roomy.LockedFor("10.8.8.8", "victim"));
    }

    // Keys that are idle (no lock running, no failure within the window) are
    // dropped before any other, whatever their age: a full table holding two
    // of them, the lock of its oldest key still running, takes the new address
    // and name by dropping the two and keeps that lock. An idle key is what
    // nothing needs, and dropping a live lock to make room for it would let
    // somebody out of it. The idle ones here ended their lock this very
    // instant and have no failures, so they are also the most recently seen.
    [Fact]
    public void ANewKeyOnAFullTable_DropsIdleKeysFirst()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        SignInThrottle full = Seeded(Table(10_000, ("name:idle1", [], now), ("name:idle2", [], now)));

        full.Failed("10.9.9.9", "newcomer");

        Assert.NotNull(full.LockedFor("10.8.8.8", "victim"));
    }

    // A key whose last failure is exactly as old as the window is not idle,
    // and only one older is: with one new name to make room for in a full
    // table, and a key with such a failure that is not the oldest, the oldest
    // goes. Counting the edge as idle would drop the wrong key and leave the
    // oldest lock standing past the table's bound.
    [Fact]
    public void AKeyAtTheEdgeOfTheWindow_IsNotIdle()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        SignInThrottle full = Seeded(Table(10_000, ("name:edge", [now - SignInThrottle.Window], DateTimeOffset.MinValue), ("address:10.9.9.9", [now - TimeSpan.FromMinutes(1)], DateTimeOffset.MinValue)));

        full.Failed("10.9.9.9", "newcomer");

        Assert.Null(full.LockedFor("10.8.8.8", "victim"));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void Fail(IPAddress address, string name, int times)
    {
        for (int attempt = 0; attempt < times; attempt++)
        {
            _throttle.Failed(address.ToString(), name);
        }
    }
}
