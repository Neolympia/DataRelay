using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.Tests.StartOver;

// A data folder laid out as the studio lays it out, with a station, a
// credential and the accounts kept under a key that then stops opening, and
// the code DataRelay writes when it finds it so.
internal sealed class LostKeyFolder : IDisposable
{
    private static readonly byte[] LostKey = [1, 2, 3];

    public string Data { get; } = Directory.CreateTempSubdirectory("datarelay-lost-key-").FullName;

    public string Stations => Path.Combine(Data, "stations");

    public string Secrets => Path.Combine(Data, "secrets");

    public string KeyFile => Path.Combine(Secrets, "data.key");

    public StartOverCode Code => new(Data);

    public string SetAside => new SetAsideFolder(Data, TimeProvider.System).Location;

    public DataSeal Seal(IDataKeyKeeper? keeper = null) => StudioSeal.Of(Stations, Secrets, Data, keeper ?? new PlainKeyKeeper());

    // The key's working bytes, to put back when a test has the fault go away.
    public byte[] KeepThenLose()
    {
        DataSeal seal = Seal();
        StationFile.SealedIn(Stations, seal).Write("line1", [1]);
        new SealedSecrets(Secrets, seal).Save("PlantDb", TestCredential.Of("Server=sql01"));
        AccessSetup.FolderIn(Data, seal).Write("users", [1]);
        byte[] working = File.ReadAllBytes(KeyFile);
        File.WriteAllBytes(KeyFile, LostKey);
        Code.WriteNew();
        return working;
    }

    // Puts back the bytes of a key that will not open.
    public void Lose() => File.WriteAllBytes(KeyFile, LostKey);

    public bool AllInPlace() =>
        File.Exists(KeyFile)
        && Directory.GetFiles(Stations, "*.sealed").Length == 1
        && Directory.GetFiles(Secrets, "*.sealed").Length == 1
        && Directory.GetFiles(Data, "*.sealed").Length == 1;

    // The lost key is gone too: in its place there is none, or a new one, as
    // made by the entry that opens the log's new chain.
    public bool NoneLeft() =>
        !(File.Exists(KeyFile) && File.ReadAllBytes(KeyFile).SequenceEqual(LostKey))
        && new[] { Stations, Secrets, Data }.All(folder => Directory.GetFiles(folder, "*.sealed").Length == 0);

    public void Dispose() => Directory.Delete(Data, recursive: true);
}
