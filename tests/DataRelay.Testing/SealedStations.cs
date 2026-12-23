using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// Puts a station's JSON where the studio keeps what was applied, which is what
// the engine runs at a start: encrypted under the data key held in keyFolder,
// so a test reads it back through the same seal as the engine. The keeper
// protects nothing, so it runs on every system.
public static class SealedStations
{
    public static DataSeal SealFor(string keyFolder, string stationsFolder) =>
        new(keyFolder, new PlainKeyKeeper(), stationsFolder);

    public static string Write(string stationsFolder, string keyFolder, string id, string json)
    {
        SealedFolder folder = StationFile.OnlineSealedIn(stationsFolder, SealFor(keyFolder, stationsFolder));
        folder.Write(id, Encoding.UTF8.GetBytes(json));
        return folder.PathOf(id);
    }
}
