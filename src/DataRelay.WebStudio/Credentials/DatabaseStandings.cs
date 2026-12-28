using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Credentials;

// Whether the databases the kept credentials connect to answer. Asked only
// when somebody looks, and once for everybody looking: an answer is shared for
// a while, so many open pages load a server no more than one. A login the
// server turned away is not asked again by itself, since each wrong password
// counts towards locking it: only a new value or a person asking does.
public sealed class DatabaseStandings(SealedSecrets secrets, PieceCatalog catalog, TimeProvider time, TimeSpan? wait = null)
{
    // Shorter than the time between two readings of an open page, so each one
    // finds a new answer.
    public static readonly TimeSpan SharedFor = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan DatabaseWait = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _wait = wait ?? DatabaseWait;
    private readonly TypedTries _tries = new(time);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Asking> _asked = new(StringComparer.OrdinalIgnoreCase);

    // Every credential that is kept and reads, by name.
    public async Task<IReadOnlyList<DatabaseStanding>> ListAsync(CancellationToken ct)
    {
        IReadOnlyCollection<string> names = [.. secrets.Names()];
        lock (_lock)
        {
            foreach (string gone in _asked.Keys.Except(names, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                _asked.Remove(gone);
            }
        }

        DatabaseStanding[] standings = await Task.WhenAll(names.Select(name => Ask(name, again: false)).OfType<Task<DatabaseStanding>>()).WaitAsync(ct);
        return [.. standings.OrderBy(each => each.Name, StringComparer.OrdinalIgnoreCase)];
    }

    // One asked now, because a person wants to know.
    public async Task<Reply> CheckAsync(string name, CancellationToken ct) =>
        SealedSecrets.IsValidName(name) && Ask(name, again: true) is { } asking
            ? Reply.Ok(await asking.WaitAsync(ct))
            : Reply.No(new Refusal("credentials.notFound", "No such credential is kept."), StatusCodes.Status404NotFound);

    // A connection typed and not kept: tried once, and forgotten. Account is
    // whoever typed it.
    public async Task<Reply> TryAsync(TypedConnection typed, string account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(account);
        if (typed.Read(catalog, out Reply? refused) is not (var provider, var connection))
        {
            return refused!;
        }

        if (_tries.Enter(account) is { } shut)
        {
            return shut;
        }

        return Reply.Ok(await TriedAsync(provider, connection, account).WaitAsync(ct));
    }

    // Not under the caller's cancellation: a driver goes on for a while after
    // whoever asked has left, and so does the server, which may refuse the
    // login. The place is left, and the refusal counted, once it has ended.
    private async Task<ConnectionAnswer> TriedAsync(IDatabaseProvider provider, Secret connection, string account)
    {
        ConnectionAnswer? answer = null;
        try
        {
            answer = await AskAsync(provider, connection);
            return answer;
        }
        finally
        {
            _tries.Leave(account, answer?.Standing == ConnectionStanding.LoginRefused);
        }
    }

    private Task<DatabaseStanding>? Ask(string name, bool again)
    {
        if (secrets.Open(name).Value is not { } kept || catalog.Provider(kept.Provider) is not { } provider)
        {
            return null;
        }

        lock (_lock)
        {
            if (_asked.TryGetValue(name, out Asking? last) && last.Holds(kept, again))
            {
                return last.Answer;
            }

            // Not under the caller's cancellation: others may be waiting for
            // the same answer.
            var asking = new Asking(kept, () => StandingAsync(name, provider, kept.Connection), time);
            _asked[name] = asking;
            return asking.Answer;
        }
    }

    private async Task<DatabaseStanding> StandingAsync(string name, IDatabaseProvider provider, Secret connection)
    {
        ConnectionAnswer answer = await AskAsync(provider, connection);
        return new DatabaseStanding(name, answer.Standing, answer.Detail, time.GetUtcNow());
    }

    // Away from the caller's thread, which may hold the lock: a driver can
    // work for a while before it first waits.
    private async Task<ConnectionAnswer> AskAsync(IDatabaseProvider provider, Secret connection)
    {
        using var limit = new CancellationTokenSource(_wait);
        try
        {
            return await Task.Run(() => provider.Check.AskAsync(connection, limit.Token), limit.Token);
        }
        catch (OperationCanceledException)
        {
            return new ConnectionAnswer(ConnectionStanding.Unreachable);
        }
        catch (ArgumentException)
        {
            // A driver may refuse, as it opens it, a connection its own format
            // took: that credential does not answer, and the others still do.
            // The reason is left out, since it may quote the connection.
            return new ConnectionAnswer(ConnectionStanding.Unreachable);
        }
    }

    private sealed class Asking
    {
        private readonly Credential _credential;
        private readonly TimeProvider _time;
        private volatile Given? _given;

        public Asking(Credential credential, Func<Task<DatabaseStanding>> ask, TimeProvider time)
        {
            _credential = credential;
            _time = time;
            Answer = RememberedAsync(ask);
        }

        public Task<DatabaseStanding> Answer { get; }

        // Whether this answer still stands for the credential as kept now. Its
        // age is a count no change of the computer's clock moves.
        public bool Holds(Credential now, bool again) =>
            _credential.Provider == now.Provider
            && _credential.Connection.Reveal() == now.Connection.Reveal()
            && (!Answer.IsCompleted
                || (!again && _given is { } given && (given.Standing == ConnectionStanding.LoginRefused || _time.GetElapsedTime(given.At) < SharedFor)));

        private async Task<DatabaseStanding> RememberedAsync(Func<Task<DatabaseStanding>> ask)
        {
            DatabaseStanding standing = await ask();
            _given = new Given(standing.Standing, _time.GetTimestamp());
            return standing;
        }

        private sealed record Given(ConnectionStanding Standing, long At);
    }
}
