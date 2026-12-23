using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Stations;

// Whether a saved file goes online only once a second person has approved it,
// for every station alike. On is a file being there, whatever it holds: one
// that will not open is still on, since damage must not take a defence away.
public sealed class FourEyesSwitch(string dataDirectory, DataSeal seal)
{
    public const string FileName = "four-eyes";

    private readonly SealedFolder _file = SealedIn(dataDirectory, seal);

    public static SealedFolder SealedIn(string dataDirectory, DataSeal seal) => new(dataDirectory, "four eyes", seal);

    public bool On => _file.Open(FileName).State != SealedState.Absent;

    public void Set(bool on)
    {
        if (on)
        {
            _file.Write(FileName, "on"u8.ToArray());
        }
        else
        {
            _file.Delete(FileName);
        }
    }
}
