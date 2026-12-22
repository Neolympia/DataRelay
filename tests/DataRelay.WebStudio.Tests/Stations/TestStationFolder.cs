using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Tests.Stations;

// A station folder as the studio keeps it, encrypted under a key that lives in
// a subfolder of its own, so that a test counting the files in the folder
// counts stations only. The key is made by the first save.
internal static class TestStationFolder
{
    public static StationFolder In(string directory) =>
        new(directory, new DataSeal(Path.Combine(directory, "secrets"), new PlainKeyKeeper(), directory));
}
