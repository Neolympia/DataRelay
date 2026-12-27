using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class ClosedSessionsTest : IDisposable
{
    private static readonly TimeSpan Life = AccessSetup.LongestSession;

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-closed-").FullName;
    private readonly ManualClock _clock = new();
    private readonly ClosedSessions _closed;

    public ClosedSessionsTest() => _closed = new ClosedSessions(_clock, Folder);

    private SealedFolder Folder => AccessSetup.FolderIn(_directory, TestSeal.In(_directory));

    private string File => Folder.PathOf(ClosedSessions.FileName);

    private DateTimeOffset Now => _clock.GetUtcNow();

    // A closed session is refused and every other session, of the same
    // account or not, is not. Refusing too little reopens a signed-out
    // session; refusing too much throws people out who never left.
    [Fact]
    public void Close_RefusesThatSessionOnly()
    {
        _closed.Close("mario", "a", Now + Life);

        Assert.True(_closed.IsClosed("a", Now));
        Assert.False(_closed.IsClosed("b", Now));
        Assert.False(_closed.IsClosed("A", Now));
    }

    // Restarting the service - or making it crash - does not reopen a
    // session that was signed out of.
    [Fact]
    public void ClosedSessions_SurviveARestart()
    {
        _closed.Close("mario", "a", Now + Life);

        var restarted = new ClosedSessions(_clock, Folder);

        Assert.True(restarted.IsClosed("a", Now));
        Assert.False(restarted.IsClosed("b", Now));
    }

    // An entry stays listed until its session would have expired anyway,
    // and is dropped after, at the next change: kept a second too little a
    // copied cookie works again; kept forever the file only grows. Tried a
    // second before and a second after the expiry.
    [Fact]
    public void Entry_IsDroppedOnceItsSessionWouldHaveExpired()
    {
        _closed.Close("mario", "a", Now + Life);

        _clock.Advance(Life - TimeSpan.FromSeconds(1));
        _closed.Close("mario", "b", Now + Life);
        Assert.True(_closed.IsClosed("a", Now - Life));

        _clock.Advance(TimeSpan.FromSeconds(2));
        _closed.Close("mario", "c", Now + Life);
        Assert.False(_closed.IsClosed("a", Now - Life));
        Assert.True(_closed.IsClosed("b", Now - Life));
        Assert.True(_closed.IsClosed("c", Now));
    }

    // A mark left by a clock that ran ahead, set right since, or by a clock
    // set back after it, still closes every session begun before now, and none
    // begun after, also once restarted. Risk: nobody able to sign in until the
    // time the mark names, days or years away, or a session a restore had
    // ended open again.
    [Fact]
    public void AMarkAheadOfTheClock_ClosesOnlyWhatBeganBeforeNow()
    {
        _closed.CloseAll();
        _clock.Advance(-TimeSpan.FromDays(400));

        _closed.Begins();
        DateTimeOffset begun = Now;
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(_closed.IsClosed("new", begun));
        Assert.True(_closed.IsClosed("old", begun - TimeSpan.FromSeconds(1)));
        var restarted = new ClosedSessions(_clock, Folder);
        Assert.False(restarted.IsClosed("new", begun));
        Assert.True(restarted.IsClosed("old", begun - TimeSpan.FromSeconds(1)));
    }

    // A session that has already expired is not listed: no cookie of it
    // can be used, and listing it would only grow the file.
    [Fact]
    public void Close_OfAnExpiredSession_ListsNothing()
    {
        _closed.Close("mario", "a", Now);

        Assert.False(_closed.IsClosed("a", Now));
    }

    // A file that cannot be read cannot say which sessions were closed, so
    // every session begun before it was read is refused, and those begun
    // after are not; the file is written anew so the next start reads it.
    // Starting afresh instead would reopen every signed-out session; refusing
    // to start would stop the studio over a file nobody needs to repair.
    // Tried with a file that will not open and with one that opens to no JSON.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DamagedFile_RefusesEverySessionBegunBefore(bool opens)
    {
        if (opens)
        {
            Folder.Write(ClosedSessions.FileName, Encoding.UTF8.GetBytes("{ this is not json"));
        }
        else
        {
            Folder.Write(ClosedSessions.FileName, [0]);
            System.IO.File.WriteAllText(File, "{ this is not json");
        }

        var restarted = new ClosedSessions(_clock, Folder);

        Assert.True(restarted.IsClosed("any", Now - TimeSpan.FromSeconds(1)));
        Assert.False(restarted.IsClosed("any", Now));
        _clock.Advance(TimeSpan.FromMinutes(1));
        var next = new ClosedSessions(_clock, Folder);
        Assert.True(next.IsClosed("any", Now - TimeSpan.FromMinutes(1) - TimeSpan.FromSeconds(1)));
        Assert.False(next.IsClosed("any", Now - TimeSpan.FromMinutes(1)));
    }

    // Close says an account has gone past MostPerAccount on the closing
    // that goes past it, not before, counting the name in any case and no
    // other account's entries; Forget then drops that account's entries
    // alone. Without the limit a loop of sign-ins and sign-outs grows the
    // file without end.
    [Fact]
    public void Close_PastTheLimit_SaysSo_AndForgetDropsThatAccountOnly()
    {
        _closed.Close("luigi", "other", Now + Life);
        for (int i = 1; i < ClosedSessions.MostPerAccount; i++)
        {
            Assert.False(_closed.Close("mario", $"s{i}", Now + Life));
        }

        Assert.False(_closed.Close("Mario", "last", Now + Life));
        Assert.True(_closed.Close("MARIO", "over", Now + Life));

        _closed.Forget("mario");
        for (int i = 1; i < ClosedSessions.MostPerAccount; i++)
        {
            Assert.False(_closed.IsClosed($"s{i}", Now));
        }

        Assert.False(_closed.IsClosed("last", Now));
        Assert.False(_closed.IsClosed("over", Now));
        Assert.True(_closed.IsClosed("other", Now));
    }

    // Forgetting an account's entries is kept on disk: after a restart the
    // sessions it dropped are not listed again. Otherwise a restart would bring
    // back entries the account's sessions no longer need, and a file that only
    // grew would refuse sessions it should not.
    [Fact]
    public void Forget_IsKeptAcrossARestart()
    {
        _closed.Close("mario", "a", Now + Life);
        _closed.Close("luigi", "b", Now + Life);

        _closed.Forget("mario");
        var restarted = new ClosedSessions(_clock, Folder);

        Assert.False(restarted.IsClosed("a", Now));
        Assert.True(restarted.IsClosed("b", Now));
    }

    // A file that opens to no sessions at all, or to an entry with no account
    // (alone or beside a good one), says nothing of which sessions were
    // closed and is treated as damaged: every session begun before it was
    // read is refused. A null taken for an empty list would reopen every
    // session that was signed out of.
    [Theory]
    [InlineData("null")]
    [InlineData("""{"closedBefore":"2020-01-01T00:00:00+00:00","sessions":null}""")]
    [InlineData("""{"closedBefore":"2020-01-01T00:00:00+00:00","sessions":{"a":null}}""")]
    [InlineData("""{"closedBefore":"2020-01-01T00:00:00+00:00","sessions":{"a":{"expires":"2999-01-01T00:00:00+00:00"}}}""")]
    [InlineData("""{"closedBefore":"2020-01-01T00:00:00+00:00","sessions":{"a":{"account":"mario","expires":"2999-01-01T00:00:00+00:00"},"b":null}}""")]
    public void AFileHoldingNoSessionsOrAnEntryWithoutAnAccount_IsDamaged(string content)
    {
        Folder.Write(ClosedSessions.FileName, Encoding.UTF8.GetBytes(content));

        var restarted = new ClosedSessions(_clock, Folder);

        Assert.True(restarted.IsClosed("any", Now - TimeSpan.FromSeconds(1)));
        Assert.False(restarted.IsClosed("any", Now));
    }

    // A file that is whole keeps the point in time it says and the sessions it
    // lists: reading it is not taking it for damaged, so sessions begun after
    // that point and not listed stay open, no new point is set and the file is
    // not written anew (a field the service does not write stays in it, which
    // shows it was left alone). Taking every file for damaged would sign
    // everybody out at each restart.
    [Fact]
    public void AWholeFile_IsReadAsItIs()
    {
        const string Whole = """{"closedBefore":"2020-01-01T00:00:00+00:00","sessions":{"a":{"account":"mario","expires":"2999-01-01T00:00:00+00:00"}},"kept":1}""";
        Folder.Write(ClosedSessions.FileName, Encoding.UTF8.GetBytes(Whole));

        var restarted = new ClosedSessions(_clock, Folder);

        Assert.True(restarted.IsClosed("a", Now));
        Assert.False(restarted.IsClosed("b", Now - TimeSpan.FromDays(30)));
        Assert.Equal(Whole, Encoding.UTF8.GetString(Folder.Open(ClosedSessions.FileName).Value!));
    }

    // On disk the file shows nothing of who signed out: a copy of the disk
    // names no account. Tried with one session of mario's.
    [Fact]
    public void File_HoldsNoNameInClear()
    {
        _closed.Close("mario", "a", Now + Life);

        Assert.DoesNotContain("mario", Encoding.Latin1.GetString(System.IO.File.ReadAllBytes(File)), StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
