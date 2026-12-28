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

    // A name is shut from an address only when the wrong passwords for it there
    // reach the allowed number; one less leaves it open. A limit that triggers
    // early locks out people who mistype a password once or twice.
    [Fact]
    public void FewerFailuresThanAllowed_LeaveTheNameOpen()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress - 1);

        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // Wrong passwords for one name from one address shut that name there, and
    // nothing else: another name at the same address, and the same name from
    // another address, stay open. Risk: on a panel a whole shift shares, one
    // person's typing slips shut everybody out; and somebody guessing Mario's
    // password keeps Mario out from every computer.
    [Fact]
    public void TooManyFailuresForANameFromAnAddress_ShutThatNameThereAlone()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress);

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "luigi"));
        Assert.Null(_throttle.LockedFor(Colleague.ToString(), "mario"));
    }

    // Guessing spread over many names from one address meets the address's own
    // limit, which shuts it for every name, also one never tried, and leaves
    // other addresses open. Risk: a guesser who tries a common password on
    // each account in turn never reaches a limit counted by name.
    [Fact]
    public void TooManyFailuresFromAnAddress_ShutItForEveryName()
    {
        FailForManyNames(Guesser.ToString(), SignInThrottle.AllowedFromAddress - 1);
        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "someone"));

        _throttle.Failed(Guesser.ToString(), "one more");

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "someone"));
        Assert.Null(_throttle.LockedFor(Colleague.ToString(), "someone"));
    }

    // Each wrong password after the one that shuts the door shuts it for
    // longer: 1, 2, 4, 8 and then always 15 minutes, each tried the moment the
    // lock before it runs out, and never a moment sooner. Risk: with one fixed
    // time a mistyped password costs as much as an attack, or an attack as
    // little as a mistyped password.
    [Fact]
    public void EachFurtherFailure_ShutsForLonger()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress);

        foreach (int minutes in new[] { 1, 2, 4, 8, 15, 15, 15 })
        {
            Assert.Equal(TimeSpan.FromMinutes(minutes), _throttle.LockedFor(Guesser.ToString(), "mario"));
            _clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromTicks(1));
            Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
            _clock.Advance(TimeSpan.FromTicks(1));
            Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
            Fail(Guesser, "mario", 1);
        }
    }

    // Once a lock has run out one password is checked at a time: the first to
    // come gets its turn, the next waits for it, and when that one is wrong
    // too it is told the new, longer lock, unchecked. Risk: with no room left
    // nobody would ever get in again; with room for more, passwords sent
    // together would be tried several for each lock.
    [Fact]
    public async Task AfterALock_OnePasswordIsCheckedAtATime()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress);
        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Null(await _throttle.EnterAsync(Guesser.ToString(), "mario", ct).WaitAsync(TimeSpan.FromSeconds(10), ct));
        Task<TimeSpan?> next = _throttle.EnterAsync(Guesser.ToString(), "mario", ct);
        Assert.False(next.IsCompleted);
        Fail(Guesser, "mario", 1);
        _throttle.Leave(Guesser.ToString(), "mario");

        Assert.Equal(TimeSpan.FromMinutes(2), await next.WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    // However a guesser paces the tries, one address gets no more of them in a
    // day than its limit, the four steps up to the longest wait and four an
    // hour after that: tried minute by minute for a day, each try for a name
    // of its own, as many at once as the first number says and then a pause of
    // as many minutes as the second. Risk: a count that forgets faster than
    // its locks last rewards whoever stays just below the limit, who is never
    // shut out at all.
    [Theory]
    [InlineData(100, 1)]
    [InlineData(1, 1)]
    [InlineData(1, 14)]
    [InlineData(1, 15)]
    [InlineData(9, 15)]
    [InlineData(9, 16)]
    [InlineData(9, 135)]
    [InlineData(10, 60)]
    [InlineData(100, 210)]
    public void AnyPaceOfGuessing_GetsFourTriesAnHourAtMost(int atOnce, int pause)
    {
        int tries = 0;
        for (int minute = 0; minute < 24 * 60; minute += pause)
        {
            for (int each = 0; each < atOnce && _throttle.LockedFor(Guesser.ToString(), $"name{tries}") is null; each++)
            {
                _throttle.Failed(Guesser.ToString(), $"name{tries++}");
            }

            _clock.Advance(TimeSpan.FromMinutes(pause));
        }

        Assert.InRange(tries, 1, SignInThrottle.AllowedFromAddress + 4 + (24 * 4));
    }

    // An address where somebody mistypes a password every quarter of an hour,
    // all day long, is never shut. Risk: a panel that a whole plant signs in
    // at adds up everybody's slips until it keeps them all out.
    [Fact]
    public void ASlipEveryQuarterOfAnHour_NeverShutsASharedAddress()
    {
        for (int slip = 0; slip < 24 * 4; slip++)
        {
            _throttle.Failed(Colleague.ToString(), $"operator{slip}");
            Assert.Null(_throttle.LockedFor(Colleague.ToString(), "someone"));
            _clock.Advance(TimeSpan.FromMinutes(15));
        }
    }

    // After any number of wrong passwords an address left alone has forgotten
    // them all within three hours and a half: its whole limit is there again,
    // even after a day of guessing. Risk: a count that grows without end keeps
    // a shared address one slip away from a long lock for days.
    [Fact]
    public void ADayOfGuessing_IsForgottenInThreeHoursAndAHalf()
    {
        for (int minute = 0; minute < 24 * 60; minute++)
        {
            if (_throttle.LockedFor(Guesser.ToString(), $"name{minute}") is null)
            {
                _throttle.Failed(Guesser.ToString(), $"name{minute}");
            }

            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        _clock.Advance(TimeSpan.FromMinutes(210));
        FailForManyNames(Guesser.ToString(), SignInThrottle.AllowedFromAddress - 1);

        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "someone"));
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

    // The name's own limit does not hold its owner where they signed in from in
    // the last thirty days, also after a restart, nor over the local channel;
    // from anywhere else it does, and so it does again there once the thirty
    // days are past. The limits of the address, and of the name at that
    // address, still hold there. Risk: whoever reaches the page keeping an
    // administrator out of it, a wrong password every quarter of an hour; or a
    // known address where a password can be guessed at without end.
    [Fact]
    public void WhereTheNameSignedInLately_ItsOwnLimitDoesNotHold()
    {
        _throttle.Succeeded(Colleague.ToString(), "Mario");
        ShutEverywhere("mario");
        _clock.Advance(TimeSpan.FromSeconds(1));

        var restarted = new SignInThrottle(_clock, Folder);
        foreach (SignInThrottle each in new[] { _throttle, restarted })
        {
            Assert.Null(each.LockedFor(Colleague.ToString(), "mario"));
            Assert.Null(each.LockedFor(@"local channel, PLANT\admin", "mario"));
            Assert.NotNull(each.LockedFor("10.0.0.8", "mario"));
        }

        Fail(Colleague, "mario", SignInThrottle.AllowedForNameFromAddress);
        Assert.NotNull(_throttle.LockedFor(Colleague.ToString(), "mario"));

        _clock.Advance(TimeSpan.FromDays(30));
        ShutEverywhere("mario");
        Assert.NotNull(_throttle.LockedFor(Colleague.ToString(), "mario"));
    }

    // Getting in from a known place leaves the name's own count as it is.
    // Risk: an owner who signs in every morning giving a guesser elsewhere ten
    // tries more each time.
    [Fact]
    public void ASignInFromAKnownPlace_FreesNoGuesserElsewhere()
    {
        _throttle.Succeeded(Colleague.ToString(), "mario");
        ShutEverywhere("mario");

        _throttle.Succeeded(Colleague.ToString(), "mario");
        _throttle.Succeeded(@"local channel, PLANT\admin", "mario");

        Assert.NotNull(_throttle.LockedFor("10.0.0.8", "mario"));
    }

    // A place becoming known while a password is checked, or known already,
    // leaves no check counted as still going on: many sign-ins later the name
    // can still be tried from elsewhere. Risk: a name whose turns run out for
    // good, until DataRelay restarts.
    [Fact]
    public async Task ASignInFromANewPlace_GivesItsTurnBack()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        for (int turn = 0; turn < 2 * SignInThrottle.AllowedForName; turn++)
        {
            string place = $"10.1.0.{turn / 2}";
            Assert.Null(await _throttle.EnterAsync(place, "mario", ct).WaitAsync(TimeSpan.FromSeconds(10), ct));
            _throttle.Succeeded(place, "mario");
            _throttle.Leave(place, "mario");
        }

        Assert.Null(await _throttle.EnterAsync(Guesser.ToString(), "mario", ct).WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    // At most 64 places are kept for a name, the one unused for longest going
    // first. Risk: an account that signs in from ever new addresses filling
    // the memory and the disk.
    [Fact]
    public void TheOldestPlace_GivesWayToANewOne()
    {
        for (int machine = 0; machine <= 64; machine++)
        {
            _throttle.Succeeded($"10.1.0.{machine}", "mario");
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        ShutEverywhere("mario");

        Assert.NotNull(_throttle.LockedFor("10.1.0.0", "mario"));
        Assert.Null(_throttle.LockedFor("10.1.0.1", "mario"));
    }

    // An IPv6 address counts by its network of 64 bits, but a link-local one,
    // whose network is the same on every cable, by itself. Risk: a computer
    // that takes a new address of its network at each try never locked, or one
    // on the cable locking out all the others.
    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("fe80::1%4", "fe80::2%4", false)]
    public void AnIPv6Address_CountsByItsNetwork(string guesser, string other, bool shut)
    {
        FailForManyNames(guesser, SignInThrottle.AllowedFromAddress);

        Assert.NotNull(_throttle.LockedFor(guesser, "luigi"));
        Assert.Equal(shut, _throttle.LockedFor(other, "luigi") is not null);
    }

    // One wrong password is forgotten every quarter of an hour, to the instant:
    // one fewer than the limit, the quarter passed and one more leave the name
    // open, while a moment less shuts it. Otherwise slow, occasional mistakes
    // over weeks would add up to a lock, or a guesser would get a try back
    // before its time.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void OneFailureIsForgotten_EveryQuarterOfAnHour(long ticksShort, bool shut)
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress - 1);
        _clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromTicks(ticksShort));
        Fail(Guesser, "mario", 1);

        Assert.Equal(shut, _throttle.LockedFor(Guesser.ToString(), "mario") is not null);
    }

    // Signing in with an account of your own must not wipe your address's
    // count, or a guesser with one could carry on forever.
    [Fact]
    public void Success_DoesNotClearTheAddressCount()
    {
        FailForManyNames(Guesser.ToString(), SignInThrottle.AllowedFromAddress - 1);
        _throttle.Succeeded(Guesser.ToString(), "guesser");
        _throttle.Failed(Guesser.ToString(), "one more");

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "someone"));
    }

    // Signing in clears the wrong passwords counted for that name at that
    // address, and only there: as many again are allowed before the lock,
    // while those typed for the name at another address still count. Risk: a
    // person who mistypes now and then is shut out by slips made before they
    // got in; or the owner's own sign-in gives a guesser elsewhere a fresh
    // start.
    [Fact]
    public void Success_ClearsTheNameAtItsAddressAlone()
    {
        Fail(Colleague, "mario", SignInThrottle.AllowedForNameFromAddress - 1);
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress - 1);
        _throttle.Succeeded(Colleague.ToString(), "mario");
        Fail(Colleague, "mario", 1);
        Fail(Guesser, "mario", 1);

        Assert.Null(_throttle.LockedFor(Colleague.ToString(), "mario"));
        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // A lock outlives a restart of the service, or a crash, and so does how far
    // the waits have grown: the next wrong password shuts for longer. Risk: a
    // guesser who is shut out gets a fresh count by making the service restart.
    [Fact]
    public void Locks_SurviveARestart()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress);

        var restarted = new SignInThrottle(_clock, Folder);

        Assert.Equal(TimeSpan.FromMinutes(1), restarted.LockedFor(Guesser.ToString(), "mario"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        restarted.Failed(Guesser.ToString(), "mario");
        Assert.Equal(TimeSpan.FromMinutes(2), restarted.LockedFor(Guesser.ToString(), "mario"));
    }

    // A lock set by a clock that ran ahead ends when the clock is set right:
    // none ever lasts longer than the longest, so one with more left was not
    // meant to. A clock put back by less than that leaves the lock as it is.
    // Risk: everybody who mistyped a password before the clock was corrected
    // kept out for as long as it was wrong.
    [Fact]
    public void ALockSetByAClockAhead_IsOver()
    {
        Fail(Guesser, "mario", SignInThrottle.AllowedForNameFromAddress);

        _clock.Advance(-TimeSpan.FromMinutes(5));
        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));

        _clock.Advance(-TimeSpan.FromDays(1));
        Assert.Null(_throttle.LockedFor(Guesser.ToString(), "mario"));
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

    // Names that differ only in half a character (a lone UTF-16 surrogate,
    // which JSON cannot carry and writes as one stand-in) and in case are two
    // counts while DataRelay runs and one in the file: at the next start the
    // file is still read, and the stricter count holds for both. Risk: two
    // wrong passwords for names made up on purpose, by anybody who reaches
    // the page, leave a file that stops every later start.
    [Fact]
    public void NamesThatBecomeOneInTheFile_AreReadAsTheStricter()
    {
        Fail(Guesser, "mario\uD800", SignInThrottle.AllowedForNameFromAddress);
        _throttle.Failed(Guesser.ToString(), "MARIO\uD801");

        var restarted = new SignInThrottle(_clock, Folder);

        Assert.Equal(TimeSpan.FromMinutes(1), restarted.LockedFor(Guesser.ToString(), "mario\uFFFD"));
    }

    // IPv4 seen through an IPv6 socket counts as the same machine as the plain
    // IPv4 address. Risk: a guesser gets two counts, one for each form of the
    // same address.
    [Fact]
    public void MappedAddress_CountsAsTheSameMachine()
    {
        Fail(Guesser.MapToIPv6(), "mario", SignInThrottle.AllowedForNameFromAddress);

        Assert.NotNull(_throttle.LockedFor(Guesser.ToString(), "mario"));
    }

    // Over the local channel each system account counts as an origin of its
    // own: wrong passwords from one user of the machine lock that user out,
    // not another one typing commands on the same channel.
    [Fact]
    public void OnTheChannel_EachAccountIsAnOriginOfItsOwn()
    {
        FailForManyNames(@"local channel, PLANT\guesser", SignInThrottle.AllowedFromAddress);

        Assert.NotNull(_throttle.LockedFor(@"local channel, PLANT\guesser", "luigi"));
        Assert.Null(_throttle.LockedFor(@"local channel, PLANT\operator", "luigi"));
    }

    // The counts a throttle that was running left in its file: for each key
    // when its wrong passwords are all forgotten and when its lock ends, in
    // minutes from now, as the throttle keeps them.
    private SignInThrottle Seeded(IEnumerable<(string Key, int ForgottenIn, int LockedFor)> counts)
    {
        string At(int minutes) => _clock.GetUtcNow().AddMinutes(minutes).ToString("O", CultureInfo.InvariantCulture);
        string json = "{" + string.Join(",", counts.Select(count =>
            $"\"{count.Key}\":{{\"forgottenAt\":\"{At(count.ForgottenIn)}\",\"lockedUntil\":\"{At(count.LockedFor)}\"}}")) + "}";
        Folder.Write(SignInThrottle.FileName, Encoding.UTF8.GetBytes(json));
        return new SignInThrottle(_clock, Folder);
    }

    // A table of fullSize counts: the locked name "victim", the nearest to
    // being forgotten, then the others the test adds, then ordinary names with
    // one wrong password a minute old.
    private static IEnumerable<(string Key, int ForgottenIn, int LockedFor)> Table(int fullSize, params (string Key, int ForgottenIn, int LockedFor)[] others)
    {
        yield return ("name:victim", 10, 5);
        foreach ((string, int, int) other in others)
        {
            yield return other;
        }

        for (int each = 1 + others.Length; each < fullSize; each++)
        {
            yield return ($"name:ordinary{each}", 14, 0);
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

        _throttle.Succeeded("10.1.1.2", "mario");
        var restarted = new SignInThrottle(_clock, Folder);
        restarted.Failed("10.1.1.1", "mario");

        Assert.Null(restarted.LockedFor("10.1.2.1", "mario"));
        Assert.Null(_throttle.LockedFor("10.1.2.1", "mario"));
    }

    // A count is kept on disk until its last wrong password is forgotten. Tried
    // with one, ten minutes later a second, ten minutes later still somebody
    // else's (which writes the file), a restart, and then as many as the limit
    // less one: the one still counted adds to them and shuts the name. A count
    // dropped too soon would give a guesser a fresh start after each restart.
    [Fact]
    public void ACountNotYetForgotten_IsKeptOnDisk()
    {
        Fail(Guesser, "mario", 1);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Fail(Guesser, "mario", 1);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Fail(Colleague, "luigi", 1);

        var restarted = new SignInThrottle(_clock, Folder);
        for (int attempt = 0; attempt < SignInThrottle.AllowedForNameFromAddress - 1; attempt++)
        {
            restarted.Failed(Guesser.ToString(), "mario");
        }

        Assert.NotNull(restarted.LockedFor(Guesser.ToString(), "mario"));
    }

    // The table of what is being counted holds MaxTracked keys at most: when a
    // new key comes to a full table the one nearest to being forgotten goes,
    // so a flood of invented names grows nothing without end. Tried with a
    // table of exactly that size and a wrong password for a new name: the
    // nearest goes, and a lock further off stays. A table that never dropped
    // would grow without bound; one that dropped any other key would let
    // somebody out of a lock with more left to run.
    [Fact]
    public void ANewKeyOnAFullTable_DropsTheNearestToBeingForgotten()
    {
        SignInThrottle full = Seeded(Table(10_000, ("name:locked", 40, 5)));

        full.Failed("10.9.9.9", "newcomer");

        Assert.Null(full.LockedFor("10.8.8.8", "victim"));
        Assert.NotNull(full.LockedFor("10.8.8.8", "locked"));
    }

    // Below MaxTracked nothing is dropped: with room for the three counts of a
    // wrong password for a new name from a new address, every key keeps its
    // lock. Dropping early would free a locked name before its time.
    [Fact]
    public void ANewKeyWithRoomLeft_DropsNothing()
    {
        SignInThrottle roomy = Seeded(Table(9_997));

        roomy.Failed("10.9.9.9", "newcomer");

        Assert.NotNull(roomy.LockedFor("10.8.8.8", "victim"));
    }

    // Keys already forgotten are dropped before any other: a full table with
    // three of them takes the three counts of a wrong password for a new name
    // from a new address and keeps every lock. Dropping a live lock while
    // there is something nobody needs would let somebody out of it.
    [Fact]
    public void ANewKeyOnAFullTable_DropsForgottenKeysFirst()
    {
        SignInThrottle full = Seeded(Table(10_000, ("name:forgotten1", 0, 0), ("name:forgotten2", 0, 0), ("name:forgotten3", 0, 0)));

        full.Failed("10.9.9.9", "newcomer");

        Assert.NotNull(full.LockedFor("10.8.8.8", "victim"));
    }

    // Where a new name, or a new address, is a new count, a hundred wrong
    // passwords in a quarter of an hour slow the next checks to one a second,
    // whatever name or address they are for: over loopback, and on one cable's
    // link-local network. Nobody is locked out: a name that signed in from
    // there before does not wait, nor does anybody on another cable or
    // elsewhere, and a quarter of an hour of quiet ends it. Risk: one user of
    // the computer, or one device on the cable, giving a new name at each try,
    // keeps the processors busy and fills the disk with entries of the log.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuessesFromEverNewOrigins_AreSlowedDown(bool loopback)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string Origin(int guess) => loopback ? SignInThrottle.OverLoopback($"guess{guess}") : $"fe80::{guess + 1:x}%7";
        string known = loopback ? SignInThrottle.OverLoopback("mario") : "fe80::abcd%7";
        _throttle.Succeeded(known, "mario");

        for (int guess = 0; guess < SignInPace.FreeWrong; guess++)
        {
            Assert.True(await EntersAsync(Origin(guess), $"guess{guess}"));
            _throttle.Failed(Origin(guess), $"guess{guess}");
            _throttle.Leave(Origin(guess), $"guess{guess}");
        }

        Assert.False(await EntersAsync(Origin(200), "guess200"));
        Assert.True(await EntersAsync(known, "mario"));
        Assert.True(await EntersAsync("fe80::1%8", "luigi"));
        Assert.True(await EntersAsync(Colleague.ToString(), "luigi"));

        _clock.Advance(SignInPace.Between);
        Assert.True(await EntersAsync(Origin(201), "guess201"));
        Assert.False(await EntersAsync(Origin(202), "guess202"));

        _clock.Advance(SignInPace.Remembered);
        Assert.True(await EntersAsync(Origin(203), "guess203"));
        Assert.True(await EntersAsync(Origin(204), "guess204"));

        // The clock stands still, so a check made to wait would wait for good.
        async Task<bool> EntersAsync(string address, string name)
        {
            using var givenUp = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task<TimeSpan?> entering = _throttle.EnterAsync(address, name, givenUp.Token);
            if (entering.IsCompleted)
            {
                Assert.Null(await entering);
                return true;
            }

            await givenUp.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => entering);
            return false;
        }
    }

    // Guesses sent all together from ever new origins are held to the same
    // number as one after the other: those being checked count as wrong until
    // they end. Tried with one more than pass freely, none of them ended.
    // Risk: somebody with many connections has as many checked at once as they
    // like before the first one counts.
    [Fact]
    public async Task GuessesFromEverNewOriginsSentTogether_AreHeldToTheSameNumber()
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<TimeSpan?>[] entering = [.. Enumerable.Range(0, SignInPace.FreeWrong + 1)
            .Select(guess => _throttle.EnterAsync(SignInThrottle.OverLoopback($"guess{guess}"), $"guess{guess}", over.Token))];

        Assert.All(entering[..^1], each => Assert.True(each.IsCompletedSuccessfully));
        Assert.False(entering[^1].IsCompleted);
        await over.CancelAsync();
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void Fail(IPAddress address, string name, int times)
    {
        for (int attempt = 0; attempt < times; attempt++)
        {
            _throttle.Failed(address.ToString(), name);
        }
    }

    // As many wrong passwords for a name as shut it everywhere, each from an
    // address of its own.
    private void ShutEverywhere(string name)
    {
        for (int machine = 1; machine <= SignInThrottle.AllowedForName; machine++)
        {
            _throttle.Failed($"10.2.0.{machine}", name);
        }
    }

    private void FailForManyNames(string address, int times)
    {
        for (int attempt = 0; attempt < times; attempt++)
        {
            _throttle.Failed(address, $"guessed{attempt}");
        }
    }
}
