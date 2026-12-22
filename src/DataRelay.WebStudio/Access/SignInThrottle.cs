using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Access;

// Slows down whoever guesses passwords, on two counts. The address a guess
// comes from is the main one: three wrong passwords from one address, for
// any names, shut that address for a quarter of an hour, so the guesser is
// kept out while a colleague signing in from another computer is not. The
// name is the safety net, with a higher threshold: many wrong passwords for
// one name from many addresses shut the name, against guessing spread over
// several machines, yet not so easily that one person can lock another out.
//
// While shut, no password is even checked, and names that do not exist are
// counted like real ones, so the lock gives nothing away. A success clears
// the count of its name only - never its address's, or a guesser with an
// account of their own could sign in to wipe the slate and carry on.
//
// The counts are kept on disk, so restarting the service - or making it
// crash - does not open the door again.
//
// Checking a password takes a while on purpose, and a wrong one counts only
// at the end: no more are checked at once, for an address or a name, than it
// may still get wrong, and the others wait for their turn. Guesses sent all
// together are held to the same number as guesses sent one by one.
public sealed class SignInThrottle
{
    public const int AllowedFromAddress = 3;
    public const int AllowedForName = 10;

    public const string FileName = "sign-in-locks";

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    // Beyond this many addresses and names being tracked the oldest are
    // dropped, so a flood of invented names cannot grow the table forever.
    private const int MaxTracked = 10_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _clock;
    private readonly SealedFolder _folder;
    private readonly Dictionary<string, Record> _records;

    // How many passwords are being checked, by address and by name, and what
    // completes when one of them ends. Both under the lock on _records.
    private readonly Dictionary<string, int> _checking = new(StringComparer.OrdinalIgnoreCase);
    private TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SignInThrottle(TimeProvider clock, SealedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(folder);

        _clock = clock;
        _folder = folder;
        _records = Load(folder);
    }

    // Waits for the turn to check a password, which Leave gives back once
    // the outcome is counted; the time still to wait, and no turn, when the
    // address or the name is shut, also by a check waited for here.
    public async Task<TimeSpan?> EnterAsync(string? address, string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        while (true)
        {
            Task ended;
            lock (_records)
            {
                if (LockedFor(address, name) is { } wait)
                {
                    return wait;
                }

                DateTimeOffset now = _clock.GetUtcNow();
                if (HasRoom(AddressKey(address), AllowedFromAddress, now) && HasRoom(NameKey(name), AllowedForName, now))
                {
                    _checking[AddressKey(address)] = _checking.GetValueOrDefault(AddressKey(address)) + 1;
                    _checking[NameKey(name)] = _checking.GetValueOrDefault(NameKey(name)) + 1;
                    return null;
                }

                ended = _ended.Task;
            }

            await ended.WaitAsync(ct);
        }
    }

    public void Leave(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        TaskCompletionSource ended;
        lock (_records)
        {
            foreach (string key in new[] { AddressKey(address), NameKey(name) })
            {
                if (--_checking[key] == 0)
                {
                    _checking.Remove(key);
                }
            }

            ended = _ended;
            _ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        ended.SetResult();
    }

    private bool HasRoom(string key, int allowed, DateTimeOffset now)
    {
        int wrong = _records.TryGetValue(key, out Record? record) ? record.Failures.Count(at => now - at <= Window) : 0;
        return wrong + _checking.GetValueOrDefault(key) < allowed;
    }

    // How long whoever this is must still wait, or null when they may try.
    public TimeSpan? LockedFor(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        DateTimeOffset now = _clock.GetUtcNow();
        lock (_records)
        {
            DateTimeOffset until = new[] { AddressKey(address), NameKey(name) }
                .Select(key => _records.TryGetValue(key, out Record? record) ? record.LockedUntil : DateTimeOffset.MinValue)
                .Max();

            return until > now ? until - now : null;
        }
    }

    public void Failed(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        DateTimeOffset now = _clock.GetUtcNow();
        lock (_records)
        {
            Count(AddressKey(address), AllowedFromAddress, now);
            Count(NameKey(name), AllowedForName, now);
            Save();
        }
    }

    public void Succeeded(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_records)
        {
            if (_records.Remove(NameKey(name)))
            {
                Save();
            }
        }
    }

    // The counts of a name and of an origin that name alone comes from.
    public void Forgive(string address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_records)
        {
            if (_records.Remove(NameKey(name)) | _records.Remove(AddressKey(address)))
            {
                Save();
            }
        }
    }

    private void Count(string key, int allowed, DateTimeOffset now)
    {
        if (!_records.TryGetValue(key, out Record? record))
        {
            Forget(now);
            _records[key] = record = new Record([], DateTimeOffset.MinValue);
        }

        record.Failures.RemoveAll(at => now - at > Window);
        record.Failures.Add(now);
        if (record.Failures.Count >= allowed)
        {
            record.LockedUntil = now + LockTime;
            record.Failures.Clear();
        }
    }

    private void Forget(DateTimeOffset now)
    {
        if (_records.Count < MaxTracked)
        {
            return;
        }

        foreach (string stale in _records.Where(pair => pair.Value.IsIdle(now)).Select(pair => pair.Key).ToList())
        {
            _records.Remove(stale);
        }

        if (_records.Count >= MaxTracked)
        {
            _records.Remove(_records.MinBy(pair => pair.Value.LastSeen).Key);
        }
    }

    // Written whole and moved over the old file, so a crash mid-write never
    // loses the locks already in force.
    private void Save()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        Dictionary<string, Record> live = _records.Where(pair => !pair.Value.IsIdle(now)).ToDictionary();
        _folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(live, Json));
    }

    // A file that is damaged or will not open must not keep anybody out for
    // good, nor stop the service starting; it is simply started afresh.
    private static Dictionary<string, Record> Load(SealedFolder folder)
    {
        if (folder.Open(FileName).Value is not { } content)
        {
            return new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            Dictionary<string, Record> saved = JsonSerializer.Deserialize<Dictionary<string, Record>>(content, Json) ?? [];
            return new Dictionary<string, Record>(saved, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
        }
    }

    // Where a request came from as ThisComputer.Origin tells it: an address,
    // IPv4 seen through IPv6 being the same machine, or the local channel
    // with its account, so one user of the machine cannot lock out another;
    // over loopback PasswordCheck puts the name in the origin for the same
    // reason.
    // An origin the service cannot tell is counted as one: better too strict
    // with the unknown than not strict at all.
    private static string AddressKey(string? address) =>
        "address:" + (IPAddress.TryParse(address, out IPAddress? ip) && ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : address ?? "unknown");

    private static string NameKey(string name) => "name:" + name.Trim();

    private sealed record Record(List<DateTimeOffset> Failures, DateTimeOffset LockedUntil)
    {
        public DateTimeOffset LockedUntil { get; set; } = LockedUntil;

        [JsonIgnore]
        public DateTimeOffset LastSeen => Failures.Count > 0 ? Failures.Max() : LockedUntil;

        public bool IsIdle(DateTimeOffset now) => LockedUntil <= now && Failures.All(at => now - at > Window);
    }
}
