using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Credentials;
using Xunit;

namespace DataRelay.WebStudio.Tests.Credentials;

// When the databases of the kept credentials are asked, and for how long an
// answer stands.
public sealed class DatabaseStandingsTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayStandings").FullName;
    private readonly ManualClock _clock = new();
    private readonly TestConnectionCheck _check = new();
    private readonly SealedSecrets _secrets;
    private readonly DatabaseStandings _standings;

    public DatabaseStandingsTest()
    {
        _secrets = new SealedSecrets(Path.Combine(_folder, "secrets"), TestSeal.In(_folder));
        _secrets.Save("PLANTDB", TestCredential.Of("sql01;Plant;dr;first"));
        _standings = new DatabaseStandings(_secrets, TestCatalog.With(check: _check), _clock, TimeSpan.FromMilliseconds(200));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // An answer is shared by whoever reads within its time, and asked again
    // after it. Risk: each open page adding its own connections to the server,
    // or a database shown online long after it went away.
    [Fact]
    public async Task AnAnswer_IsShared_ThenAskedAgain()
    {
        await _standings.ListAsync(Ct);
        await _standings.ListAsync(Ct);
        int shared = _check.Asked.Count;
        _check.Answering = (_, _) => Task.FromResult(new ConnectionAnswer(ConnectionStanding.Unreachable, "gone"));
        _clock.Advance(DatabaseStandings.SharedFor);

        DatabaseStanding standing = Assert.Single(await _standings.ListAsync(Ct));

        Assert.Equal(1, shared);
        Assert.Equal(new DatabaseStanding("PLANTDB", ConnectionStanding.Unreachable, "gone", _clock.GetUtcNow()), standing);
    }

    // A login the server turned away is not tried again by the page's own
    // readings, however long it stays open; a person's check tries it once,
    // and so does a new value. Risk: a wrong password repeated every half
    // minute, which locks the login on the server and stops the line using it.
    [Fact]
    public async Task ALoginTurnedAway_IsTriedAgainOnlyByAPersonOrANewValue()
    {
        _check.Answering = (connection, _) => Task.FromResult(new ConnectionAnswer(
            connection.Reveal().EndsWith("second", StringComparison.Ordinal) ? ConnectionStanding.Online : ConnectionStanding.LoginRefused));
        await _standings.ListAsync(Ct);
        _clock.Advance(TimeSpan.FromHours(8));
        Assert.Equal(ConnectionStanding.LoginRefused, Assert.Single(await _standings.ListAsync(Ct)).Standing);
        int byItself = _check.Asked.Count;

        await _standings.CheckAsync("PlantDb", Ct);
        int byAPerson = _check.Asked.Count;
        _secrets.Save("PLANTDB", TestCredential.Of("sql01;Plant;dr;second"));

        Assert.Equal((1, 2), (byItself, byAPerson));
        Assert.Equal(ConnectionStanding.Online, Assert.Single(await _standings.ListAsync(Ct)).Standing);
    }

    // A connection its driver refuses as it opens it is out of reach, alone:
    // the others keep their answers, and the refusal's words, which may quote
    // the connection, are not shown. Risk: one credential saved with a value
    // the driver does not take leaving the page with no database at all.
    [Fact]
    public async Task AConnectionItsDriverRefuses_IsUnreachable_AndTheOthersAnswer()
    {
        _secrets.Save("OTHERDB", TestCredential.Of("sql02;Plant;dr;first"));
        _check.Answering = (connection, _) => connection.Reveal().StartsWith("sql01", StringComparison.Ordinal)
            ? throw new ArgumentException("Invalid value: first.")
            : Task.FromResult(new ConnectionAnswer(ConnectionStanding.Online));

        IReadOnlyList<DatabaseStanding> standings = await _standings.ListAsync(Ct);

        DatabaseStanding refused = Assert.Single(standings, standing => standing.Name == "PLANTDB");
        Assert.Equal((ConnectionStanding.Unreachable, null), (refused.Standing, refused.Detail));
        Assert.Equal(ConnectionStanding.Online, Assert.Single(standings, standing => standing.Name == "OTHERDB").Standing);
    }

    // A database that does not answer within the wait is out of reach, and
    // does not hold back the others' answers past it. Risk: a page that waits
    // without end on one server switched off.
    [Fact]
    public async Task ADatabaseThatNeverAnswers_IsUnreachable()
    {
        _secrets.Save("OTHERDB", TestCredential.Of("sql02;Plant;dr;first"));
        _check.Answering = async (connection, ct) =>
        {
            if (connection.Reveal().StartsWith("sql01", StringComparison.Ordinal))
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            return new ConnectionAnswer(ConnectionStanding.Online);
        };

        IReadOnlyList<DatabaseStanding> standings = await _standings.ListAsync(Ct);

        Assert.Equal([("OTHERDB", ConnectionStanding.Online), ("PLANTDB", ConnectionStanding.Unreachable)], standings.Select(each => (each.Name, each.Standing)));
    }

    // A credential removed is no longer asked about nor listed. Risk: a
    // database shown that nobody can open any more.
    [Fact]
    public async Task ACredentialRemoved_IsNoLongerListed()
    {
        await _standings.ListAsync(Ct);
        _secrets.Remove("PLANTDB");

        Assert.Empty(await _standings.ListAsync(Ct));
        Assert.True((await _standings.CheckAsync("PLANTDB", Ct)).Failed);
    }
}
