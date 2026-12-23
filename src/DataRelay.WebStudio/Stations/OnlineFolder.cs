using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Stations;

// The online side on the disk: the text each station was applied with, until
// it is taken offline, which is what the next start runs (StationSet). A
// station that could not start, its credential missing say, is kept here
// without running.
public sealed class OnlineFolder(string directory, DataSeal seal)
{
    private readonly SealedFolder _files = StationFile.OnlineSealedIn(directory, seal);

    public int Count => _files.Names().Count;

    public bool Holds(string id) => _files.Holds(id);

    // Null when the file is not there, or will not open.
    public string? Read(string id) => _files.Open(id).Value is { } value ? Encoding.UTF8.GetString(value) : null;

    // Two files of one name would both stay out at the next start, so the
    // station applied takes the place of any other kept under its name: one
    // that does not run, since a name running from another file is refused
    // before. That one goes first: stopped halfway, nothing that runs is lost.
    public void Keep(string id, string name, string json)
    {
        foreach (string other in _files.Names().Where(other => !other.Equals(id, StringComparison.OrdinalIgnoreCase)))
        {
            if (string.Equals(StationReader.NameIn(Read(other)), name, StringComparison.OrdinalIgnoreCase))
            {
                _files.Delete(other);
            }
        }

        _files.Write(id, Encoding.UTF8.GetBytes(json));
    }

    public void Delete(string id) => _files.Delete(id);
}
