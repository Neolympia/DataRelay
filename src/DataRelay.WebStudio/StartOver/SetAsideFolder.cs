using System.Globalization;

namespace DataRelay.WebStudio.StartOver;

// Where starting over puts what was kept under a key that will not open: one
// folder each time, named by when. Kept for KeptFor in case the key comes
// back, the account it belongs to restored from an image of the disk, say;
// then dropped at a start, since nothing would open them any more. KeptFor is
// fixed here: making it a setting would take a field in the settings and on
// the page.
public sealed class SetAsideFolder(string dataDirectory, TimeProvider clock)
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    private const string NameFormat = "yyyy-MM-dd'T'HH-mm-ss'Z'";

    public string Location => Path.Combine(dataDirectory, "set-aside");

    public string NewPlace() =>
        Path.Combine(Location, clock.GetUtcNow().UtcDateTime.ToString(NameFormat, CultureInfo.InvariantCulture));

    // A folder not named by a time is somebody else's and stays. One that
    // cannot be deleted now is tried again at the next start.
    public IReadOnlyList<string> DropExpired()
    {
        string[] places;
        try
        {
            places = Directory.GetDirectories(Location);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing set aside, or out of reach until a later start.
            return [];
        }

        List<string> dropped = [];
        foreach (string place in places)
        {
            if (DateTime.TryParseExact(Path.GetFileName(place), NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime made)
                && clock.GetUtcNow() - new DateTimeOffset(made, TimeSpan.Zero) > KeptFor)
            {
                try
                {
                    Directory.Delete(place, recursive: true);
                    dropped.Add(place);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Left for the next start.
                }
            }
        }

        return dropped;
    }
}
