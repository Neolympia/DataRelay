using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Access;

// The sessions people signed out of. The session cookie carries everything
// it needs, so deleting it from the browser is not enough: a copy left on a
// shared machine or caught on the way would stay valid until it expired.
// Each session therefore has an id, and signing out writes that id here
// until the cookie could no longer be used anyway.
//
// The list is kept on disk, so a restart does not bring closed sessions back.
// A file that cannot be read cannot say which sessions were closed, so every
// session that began before it was read is refused: signing in again costs a
// password, a session reopened undoes the sign-out it was closed by.
public sealed class ClosedSessions
{
    // Beyond this many closed sessions still listed for one account, the
    // account's own sessions are ended in one go instead, so somebody signing
    // in and out in a loop cannot grow the file without end.
    public const int MostPerAccount = 100;

    public const string FileName = "closed-sessions";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _clock;
    private readonly SealedFolder _folder;
    private readonly Dictionary<string, Entry> _sessions;
    private DateTimeOffset _closedBefore;

    public ClosedSessions(TimeProvider clock, SealedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(folder);

        _clock = clock;
        _folder = folder;
        (_closedBefore, _sessions, bool damaged) = Load(folder, clock.GetUtcNow());
        if (damaged)
        {
            lock (_sessions)
            {
                Save();
            }
        }
    }

    // Called as a session begins, so that a mark set by a clock then ahead
    // does not refuse it.
    public void Begins()
    {
        lock (_sessions)
        {
            KeepUpWithTheClock();
        }
    }

    public bool IsClosed(string session, DateTimeOffset signedIn)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (_sessions)
        {
            KeepUpWithTheClock();
            return signedIn < _closedBefore || _sessions.ContainsKey(session);
        }
    }

    // Lists the session as closed until it would have expired by itself.
    // True when its account has now gone past MostPerAccount: the caller
    // ends the account's sessions, then calls Forget.
    public bool Close(string account, string session, DateTimeOffset expires)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(session);

        DateTimeOffset now = _clock.GetUtcNow();
        lock (_sessions)
        {
            foreach (string expired in _sessions.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToList())
            {
                _sessions.Remove(expired);
            }

            if (expires > now)
            {
                _sessions[session] = new Entry(account, expires);
            }

            Save();
            return _sessions.Values.Count(entry => SameAccount(entry, account)) > MostPerAccount;
        }
    }

    // Every session signed in until now counts as closed, whatever its
    // account: what a restore needs, since it brings back the accounts'
    // stamps of before, and with them sessions a password or role changed
    // since had ended.
    public void CloseAll()
    {
        lock (_sessions)
        {
            _closedBefore = _clock.GetUtcNow();
            Save();
        }
    }

    // Drops the account's entries once its sessions have been ended another
    // way; dropping them before would reopen them for a moment.
    public void Forget(string account)
    {
        ArgumentNullException.ThrowIfNull(account);

        lock (_sessions)
        {
            foreach (string session in _sessions.Where(pair => SameAccount(pair.Value, account)).Select(pair => pair.Key).ToList())
            {
                _sessions.Remove(session);
            }

            Save();
        }
    }

    // A mark still to come was set while the clock ran ahead, or the clock was
    // set back since: it would refuse every session until the time it names,
    // for years if need be. It becomes this moment, which still refuses all
    // those begun before; to the second, as sessions say when they began.
    private void KeepUpWithTheClock()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        if (_closedBefore > now)
        {
            _closedBefore = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
            Save();
        }
    }

    private static bool SameAccount(Entry entry, string account) => string.Equals(entry.Account, account, StringComparison.OrdinalIgnoreCase);

    // Written whole and moved over the old file, so a crash mid-write never
    // loses the sessions already closed.
    private void Save() => _folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(new Saved(_closedBefore, _sessions), Json));

    // A file that will not open says no more than a damaged one.
    private static (DateTimeOffset ClosedBefore, Dictionary<string, Entry> Sessions, bool Damaged) Load(SealedFolder folder, DateTimeOffset now)
    {
        (SealedState state, byte[]? content) = folder.Open(FileName);
        if (state == SealedState.Absent)
        {
            return (DateTimeOffset.MinValue, new Dictionary<string, Entry>(StringComparer.Ordinal), false);
        }

        Saved? saved;
        try
        {
            saved = content is null ? null : JsonSerializer.Deserialize<Saved>(content, Json);
        }
        catch (JsonException)
        {
            saved = null;
        }

        return saved?.Sessions is { } sessions && sessions.Values.All(entry => entry?.Account is not null)
            ? (saved.ClosedBefore, new Dictionary<string, Entry>(sessions, StringComparer.Ordinal), false)
            : (now, new Dictionary<string, Entry>(StringComparer.Ordinal), true);
    }

    private sealed record Saved(DateTimeOffset ClosedBefore, Dictionary<string, Entry> Sessions);

    private sealed record Entry(string Account, DateTimeOffset Expires);
}
