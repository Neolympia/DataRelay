using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Credentials;
using Microsoft.AspNetCore.Http;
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
    // after it, wherever the computer's clock is set meanwhile. Risk: each open
    // page adding its own connections to the server, or a database shown online
    // long after it went away.
    [Fact]
    public async Task AnAnswer_IsShared_ThenAskedAgain()
    {
        await _standings.ListAsync(Ct);
        await _standings.ListAsync(Ct);
        int shared = _check.Asked.Count;
        _check.Answering = (_, _) => Task.FromResult(new ConnectionAnswer(ConnectionStanding.Unreachable, "gone"));
        _clock.Set(TimeSpan.FromHours(-1));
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

    // The fifth login refused to one account, among the connections it types,
    // makes it wait, longer with each one after, and a login that works in
    // between clears nothing; another account still tries, and the wait lasts
    // as long wherever the computer's clock is set meanwhile. Risk: whoever may
    // set a credential finding a SQL Server password by trying one after
    // another from DataRelay's computer, or a clock put back keeping an account
    // out for hours.
    [Fact]
    public async Task LoginsRefusedToOneAccount_MakeItWait_AndNoOtherOne()
    {
        _check.Answering = (connection, _) => Task.FromResult(new ConnectionAnswer(
            connection.Reveal().EndsWith("right", StringComparison.Ordinal) ? ConnectionStanding.Online : ConnectionStanding.LoginRefused));
        for (int wrong = 1; wrong <= TypedTries.RefusedLogins; wrong++)
        {
            Assert.False((await TryAsync("wrong", "ivo")).Failed);
            if (wrong < TypedTries.RefusedLogins)
            {
                Assert.False((await TryAsync("right", "ivo")).Failed);
            }
        }

        Reply shut = await TryAsync("right", "Ivo");
        _clock.Set(TimeSpan.FromHours(-1));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Reply after = await TryAsync("wrong", "ivo");
        _clock.Advance(TimeSpan.FromMinutes(1));
        Reply longer = await TryAsync("wrong", "ivo");

        Assert.Equal((StatusCodes.Status429TooManyRequests, "credentials.triesShut", 60), (shut.Status, shut.Refusal!.Code, shut.Refusal.Values!["seconds"]));
        Assert.False(after.Failed);
        Assert.Equal(60, longer.Refusal!.Values!["seconds"]);
        Assert.False((await TryAsync("wrong", "olga")).Failed);
    }

    // No more connections are tried at once than TypedTries.MostUnderWay, by
    // everybody together, and one that ends leaves its place. Risk: one
    // account's tries to an address that never answers keeping the driver too
    // busy to ask any other database.
    [Fact]
    public async Task ConnectionsTried_AreFewAtOnce()
    {
        var answer = new TaskCompletionSource<ConnectionAnswer>();
        _check.Answering = (_, _) => answer.Task;
        Task<Reply>[] underWay = [.. Enumerable.Range(0, TypedTries.MostUnderWay).Select(at => TryAsync("first", $"account {at}"))];

        Reply oneMore = await TryAsync("first", "olga").WaitAsync(TimeSpan.FromSeconds(5), Ct);
        answer.SetResult(new ConnectionAnswer(ConnectionStanding.Online));
        await Task.WhenAll(underWay);

        Assert.Equal((StatusCodes.Status429TooManyRequests, "credentials.triesBusy"), (oneMore.Status, oneMore.Refusal!.Code));
        Assert.False((await TryAsync("first", "olga")).Failed);
    }

    // A try whose caller has gone keeps its place until the driver ends, and
    // a login refused after that counts like any other. Risk: requests sent
    // and dropped at once keeping the driver busy without limit, and guessing
    // a password for free.
    [Fact]
    public async Task ATryLeftByItsCaller_KeepsItsPlace_AndItsRefusalCounts()
    {
        var answer = new TaskCompletionSource<ConnectionAnswer>();
        _check.Answering = (_, _) => answer.Task;
        for (int at = 0; at < TypedTries.MostUnderWay; at++)
        {
            using var gone = new CancellationTokenSource();
            Task<Reply> left = TryAsync("wrong", "ivo", gone.Token);
            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        }

        Reply busy = await TryAsync("wrong", "ivo");
        answer.SetResult(new ConnectionAnswer(ConnectionStanding.LoginRefused));
        Reply? fifth = null;
        await Eventually.TrueAsync(() => (fifth = TryAsync("wrong", "ivo").GetAwaiter().GetResult()).Refusal?.Code != "credentials.triesBusy");

        Assert.Equal("credentials.triesBusy", busy.Refusal!.Code);
        Assert.False(fifth!.Failed);
        await Eventually.TrueAsync(() => TryAsync("wrong", "ivo").GetAwaiter().GetResult().Refusal?.Code == "credentials.triesShut");
    }

    private Task<Reply> TryAsync(string password, string account, CancellationToken? caller = null) => _standings.TryAsync(
        new TypedConnection { Provider = TestDatabaseProvider.TestName, Value = $"sql01;Plant;dr;{password}" }, account, caller ?? Ct);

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
