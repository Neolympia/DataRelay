using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// Slows down whoever guesses passwords, on three counts. The first is of one
// name from one address: a few wrong passwords shut that name there, so the
// guesser is kept out while the same person signing in from another computer,
// and a colleague at the same one, are not. The other two are safety nets with
// a higher threshold: many wrong passwords from one address, for any names,
// shut the address, and many for one name, from any addresses, shut the name,
// against guessing spread over names or over machines.
//
// The name's own count can be kept full on purpose by whoever reaches the
// page, so it does not hold its owner where they are known: at an address
// they signed in from lately (SignInPlaces), and over the local channel,
// which only the computer's administrators open. There the two other counts
// hold, and neither a wrong password nor a sign-in touches the name's: the
// owner getting in must not give a guesser elsewhere ten tries more.
//
// How long a door stays shut grows with each further wrong password
// (WrongPasswordWait), and one is forgotten for every longest wait that passes
// with the door open. The two times are the same on purpose: whether a guesser
// waits the locks out or keeps just below them, they end up with four tries an
// hour.
//
// While shut, no password is even checked, and names that do not exist are
// counted like real ones, so the lock gives nothing away. A success clears
// the counts of its name it was held to - never its address's, or a guesser
// with an account of their own could sign in to wipe the slate and carry on.
//
// The counts are kept on disk, so restarting the service - or making it
// crash - does not open the door again.
//
// Checking a password takes a while on purpose, and a wrong one counts only
// at the end: no more are checked at once, on any count, than may still go
// wrong before it shuts, and one at a time past that; the others wait for
// their turn. Guesses sent all together are held to the same number as guesses
// sent one by one.
//
// Over loopback and on a link-local network somebody can come from ever new
// origins, so no count ever fills: there the checks themselves slow down
// (SignInPace), except for a name at a place it is known at.
public sealed class SignInThrottle
{
    public const int AllowedForNameFromAddress = 3;
    public const int AllowedFromAddress = 10;
    public const int AllowedForName = 10;

    public const string FileName = "sign-in-locks";

    // Beyond this many counts the one nearest to being forgotten is dropped,
    // so a flood of invented names neither grows the table forever nor pushes
    // out a lock in force.
    private const int MaxTracked = 10_000;

    private const string LoopbackAs = "loopback as ";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _clock;
    private readonly SealedFolder _folder;
    private readonly Dictionary<string, Count> _counts;
    private readonly SignInPlaces _places;
    private readonly SignInPace _pace;

    // How many passwords are being checked, on each count, and what completes
    // when one of them ends. Both under the lock on _counts.
    private readonly Dictionary<string, int> _checking = new(StringComparer.OrdinalIgnoreCase);
    private TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SignInThrottle(TimeProvider clock, SealedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(folder);

        _clock = clock;
        _folder = folder;
        _counts = Load(folder);
        _places = new SignInPlaces(clock, folder);
        _pace = new SignInPace(clock);
    }

    // The origin of a name typed on this computer's own page, where the
    // address is everybody's.
    public static string OverLoopback(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return LoopbackAs + name.Trim();
    }

    // Waits for the turn to check a password, which Leave gives back once
    // the outcome is counted; the time still to wait, and no turn, when the
    // door is shut, also by a check waited for here.
    public async Task<TimeSpan?> EnterAsync(string? address, string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        string? shared = SharedOrigin(address);
        while (true)
        {
            Task turn;
            lock (_counts)
            {
                if (LockedFor(address, name) is { } wait)
                {
                    return wait;
                }

                DateTimeOffset now = _clock.GetUtcNow();
                if (!HeldTo(address, name).All(door => HasRoom(door.Key, door.Allowed, now)))
                {
                    turn = _ended.Task;
                }
                else if (shared is not null && !IsKnown(address, name) && _pace.Before(shared) is var pause && pause > TimeSpan.Zero)
                {
                    turn = Task.Delay(pause, ct);
                }
                else
                {
                    // On every count, those it is not held to included: the
                    // place may become a known one before Leave.
                    foreach ((string key, _) in Doors(address, name))
                    {
                        _checking[key] = _checking.GetValueOrDefault(key) + 1;
                    }

                    if (shared is not null)
                    {
                        _pace.Enter(shared);
                    }

                    return null;
                }
            }

            await turn.WaitAsync(ct);
        }
    }

    public void Leave(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        TaskCompletionSource ended;
        lock (_counts)
        {
            foreach ((string key, _) in Doors(address, name))
            {
                if (--_checking[key] == 0)
                {
                    _checking.Remove(key);
                }
            }

            if (SharedOrigin(address) is { } shared)
            {
                _pace.Leave(shared);
            }

            ended = _ended;
            _ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        ended.SetResult();
    }

    // Once a lock has run out the next wrong password shuts the door again, so
    // there is room for one alone.
    private bool HasRoom(string key, int allowed, DateTimeOffset now)
    {
        int left = allowed - (_counts.GetValueOrDefault(key)?.Wrong(now) ?? 0);
        return _checking.GetValueOrDefault(key) < Math.Max(left, 1);
    }

    // How long whoever this is must still wait, or null when they may try.
    public TimeSpan? LockedFor(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        DateTimeOffset now = _clock.GetUtcNow();
        lock (_counts)
        {
            TimeSpan wait = HeldTo(address, name).Max(door => (_counts.GetValueOrDefault(door.Key) ?? Count.None).Wait(now));
            return wait > TimeSpan.Zero ? wait : null;
        }
    }

    public void Failed(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        DateTimeOffset now = _clock.GetUtcNow();
        lock (_counts)
        {
            foreach ((string key, int allowed) in HeldTo(address, name))
            {
                if (!_counts.TryGetValue(key, out Count? count))
                {
                    MakeRoom();
                    count = Count.None;
                }

                _counts[key] = count.OneMore(allowed, now);
            }

            if (SharedOrigin(address) is { } shared)
            {
                _pace.Failed(shared);
            }

            Save();
        }
    }

    public void Succeeded(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (_counts)
        {
            Clear([.. HeldTo(address, name).Select(door => door.Key).Where(key => key != AddressKey(address))]);
            if (address is not null && !ChannelConnection.IsOrigin(address))
            {
                _places.Remember(name.Trim(), Origin(address));
            }
        }
    }

    // Every count of a name and of an origin that name alone comes from.
    public void Forgive(string address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Clear([.. Doors(address, name).Select(door => door.Key)]);
    }

    private void Clear(params string[] keys)
    {
        lock (_counts)
        {
            int before = _counts.Count;
            foreach (string key in keys)
            {
                _counts.Remove(key);
            }

            if (_counts.Count < before)
            {
                Save();
            }
        }
    }

    private void MakeRoom()
    {
        if (_counts.Count >= MaxTracked)
        {
            _counts.Remove(_counts.MinBy(pair => pair.Value.ForgottenAt).Key);
        }
    }

    // Written whole and moved over the old file, so a crash mid-write never
    // loses the locks already in force. What is forgotten goes first.
    private void Save()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        foreach (string key in _counts.Where(pair => pair.Value.ForgottenAt <= now).Select(pair => pair.Key).ToList())
        {
            _counts.Remove(key);
        }

        _folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(_counts, Json));
    }

    // A file that is damaged or will not open must not keep anybody out for
    // good, nor stop the service starting; it is simply started afresh. Two
    // keys the table tells apart may come back as one, since a name typed
    // with half a character is written with a stand-in for it: the stricter
    // count is kept for both.
    private static Dictionary<string, Count> Load(SealedFolder folder)
    {
        if (folder.Open(FileName).Value is not { } content)
        {
            return new Dictionary<string, Count>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var counts = new Dictionary<string, Count>(StringComparer.OrdinalIgnoreCase);
            foreach ((string key, Count count) in JsonSerializer.Deserialize<Dictionary<string, Count>>(content, Json) ?? [])
            {
                counts[key] = counts.TryGetValue(key, out Count? other) ? count.OrStricter(other) : count;
            }

            return counts;
        }
        catch (JsonException)
        {
            return new Dictionary<string, Count>(StringComparer.OrdinalIgnoreCase);
        }
    }

    // The counts a password is held to, each with the number of wrong ones
    // that shuts it.
    private static (string Key, int Allowed)[] Doors(string? address, string name) =>
    [
        (NameFromAddressKey(address, name), AllowedForNameFromAddress),
        (AddressKey(address), AllowedFromAddress),
        (NameKey(name), AllowedForName)
    ];

    // Those of them that hold whoever this is. Called under the lock.
    private IEnumerable<(string Key, int Allowed)> HeldTo(string? address, string name)
    {
        bool known = IsKnown(address, name);
        return Doors(address, name).Where(door => !known || door.Key != NameKey(name));
    }

    private bool IsKnown(string? address, string name) =>
        ChannelConnection.IsOrigin(address) || _places.Knows(name.Trim(), Origin(address));

    // What an origin has in common with the others the same person can come
    // from: loopback, or a cable's link-local network, which the address names
    // by its interface. Null where the address's own count is enough.
    private static string? SharedOrigin(string? address)
    {
        if (address?.StartsWith(LoopbackAs, StringComparison.Ordinal) == true)
        {
            return "loopback";
        }

        return IPAddress.TryParse(address, out IPAddress? ip) && ip.IsIPv6LinkLocal ? $"link-local {ip.ScopeId}" : null;
    }

    private static string AddressKey(string? address) => $"address:{Origin(address)}";

    private static string NameKey(string name) => $"name:{name.Trim()}";

    private static string NameFromAddressKey(string? address, string name) => $"both:{Origin(address)}\n{name.Trim()}";

    // Where a request came from as ThisComputer.Origin tells it: an address,
    // IPv4 seen through IPv6 being the same machine, or the local channel
    // with its account, so one user of the machine cannot lock out another;
    // over loopback PasswordCheck puts the name in the origin for the same
    // reason. An IPv6 address counts by its network of 64 bits, since one
    // computer may take any address of it, and a new one at each try; a
    // link-local one alone counts whole, every cable having the same network.
    // An origin the service cannot tell is counted as one: better too strict
    // with the unknown than not strict at all.
    private static string Origin(string? address)
    {
        if (!IPAddress.TryParse(address, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetworkV6 || ip.IsIPv6LinkLocal)
        {
            return address ?? "unknown";
        }

        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : $"{new IPAddress([.. ip.GetAddressBytes().Take(8), .. new byte[8]])}/64";
    }

    // The wrong passwords counted, kept as the one moment they will all be
    // forgotten. Each further one puts it off by the time one takes to be
    // forgotten, and by the lock it brings on, since none is forgotten while
    // the door is shut. It is never put off beyond what the longest wait
    // needs, so days of guessing take no longer to forget than an hour of it.
    private sealed record Count(DateTimeOffset ForgottenAt, DateTimeOffset LockedUntil)
    {
        public static readonly Count None = new(DateTimeOffset.MinValue, DateTimeOffset.MinValue);

        private static TimeSpan ForgetsOneIn => WrongPasswordWait.Longest;

        public Count OrStricter(Count other) => new(
            ForgottenAt > other.ForgottenAt ? ForgottenAt : other.ForgottenAt,
            LockedUntil > other.LockedUntil ? LockedUntil : other.LockedUntil);

        // A lock with more left than the longest one lasts was set by a clock
        // ahead of this one, and would hold until that time comes: it is over.
        public TimeSpan Wait(DateTimeOffset now) =>
            LockedUntil > now && LockedUntil - now <= WrongPasswordWait.Longest ? LockedUntil - now : TimeSpan.Zero;

        public int Wrong(DateTimeOffset now) => ForgottenAt <= now ? 0 : (int)Math.Ceiling((ForgottenAt - now) / ForgetsOneIn);

        public Count OneMore(int allowed, DateTimeOffset now)
        {
            TimeSpan? wait = WrongPasswordWait.After(Wrong(now) + 1, allowed);
            DateTimeOffset from = ForgottenAt > now ? ForgottenAt : now;
            DateTimeOffset forgotten = from + ForgetsOneIn + (wait ?? TimeSpan.Zero);
            DateTimeOffset furthest = now + (ForgetsOneIn * WrongPasswordWait.MostCounted(allowed));

            return new Count(forgotten < furthest ? forgotten : furthest, wait is null ? LockedUntil : now + wait.Value);
        }
    }
}
