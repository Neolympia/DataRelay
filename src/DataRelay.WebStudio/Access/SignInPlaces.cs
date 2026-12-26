using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Access;

// Where each account signed in from lately. The count of a name's wrong
// passwords from anywhere can be kept full by whoever reaches the page, and
// would keep its owner out as long as they like; it does not hold somebody
// who signs in from a place they have signed in from before
// (SignInThrottle). A place is forgotten when nobody of that name signs in
// from it for as long as LastsFor.
//
// Kept on disk, sealed, so a restart does not leave the owner shut out. Not
// thread-safe: the throttle asks it under its own lock.
internal sealed class SignInPlaces
{
    public const string FileName = "sign-in-places";

    // The most kept for one name, the one unused for longest going first: an
    // account that signs in from ever new addresses must not fill the file.
    public const int MostForAName = 64;

    public static readonly TimeSpan LastsFor = TimeSpan.FromDays(30);

    // A place used every day is written once a day, not at every sign-in.
    private static readonly TimeSpan WrittenEvery = TimeSpan.FromDays(1);

    private readonly TimeProvider _clock;
    private readonly SealedFolder _folder;
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _names;

    public SignInPlaces(TimeProvider clock, SealedFolder folder)
    {
        _clock = clock;
        _folder = folder;
        _names = Load(folder);
    }

    public bool Knows(string name, string origin) =>
        _names.GetValueOrDefault(name)?.TryGetValue(origin, out DateTimeOffset last) == true && _clock.GetUtcNow() - last < LastsFor;

    public void Remember(string name, string origin)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        if (!_names.TryGetValue(name, out Dictionary<string, DateTimeOffset>? places))
        {
            _names[name] = places = [];
        }

        if (places.TryGetValue(origin, out DateTimeOffset last) && now - last < WrittenEvery)
        {
            return;
        }

        places[origin] = now;
        if (places.Count > MostForAName)
        {
            places.Remove(places.MinBy(place => place.Value).Key);
        }

        Save(now);
    }

    // What is forgotten goes first. A disk that refuses the file does not
    // refuse the sign-in: the place is known until the next restart.
    private void Save(DateTimeOffset now)
    {
        foreach ((string name, Dictionary<string, DateTimeOffset> places) in _names)
        {
            foreach (string gone in places.Where(place => now - place.Value >= LastsFor).Select(place => place.Key).ToList())
            {
                places.Remove(gone);
            }

            if (places.Count == 0)
            {
                _names.Remove(name);
            }
        }

        try
        {
            _folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(_names));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // A file that will not open or is damaged is started afresh: the owner is
    // then held to the name's count until they next get in.
    private static Dictionary<string, Dictionary<string, DateTimeOffset>> Load(SealedFolder folder)
    {
        var names = new Dictionary<string, Dictionary<string, DateTimeOffset>>(StringComparer.OrdinalIgnoreCase);
        if (folder.Open(FileName).Value is not { } content)
        {
            return names;
        }

        try
        {
            foreach ((string name, Dictionary<string, DateTimeOffset>? places) in JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, DateTimeOffset>?>>(content) ?? [])
            {
                names[name] = places ?? [];
            }
        }
        catch (JsonException)
        {
            names.Clear();
        }

        return names;
    }
}
