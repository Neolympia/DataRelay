using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

// A data key kept under one administrator's password, for the tests of what
// unlocks it.
internal static class LockedKey
{
    // Where Under puts its station, line1.
    public static string StationsIn(string root) => Path.Combine(root, "stations");

    // A station sealed under a key then put under name's password, in root,
    // and a keeper that has just started, holding nothing.
    public static (DataSeal Seal, SlotKeeper Keeper) Under(string root, KeySlots slots, string name, Secret password)
    {
        string stations = StationsIn(root);
        string secrets = Path.Combine(root, "secrets");
        Directory.CreateDirectory(stations);
        var working = new DataSeal(secrets, new SlotKeeper(new PlainKeyKeeper()), stations);
        StationFile.SealedIn(stations, working).Write("line1", [1]);
        working.Rekeep(key => slots.Put(null, key, name, password));

        var started = new SlotKeeper(new PlainKeyKeeper());
        return (new DataSeal(secrets, started, stations), started);
    }

    // The key back under the system's protection, as a key copy put back
    // leaves it.
    public static async Task PutBackAsync(DataSeal seal, KeySlots slots, string name, Secret password, CancellationToken cancellationToken)
    {
        string keyFile = Assert.IsType<string>(seal.KeyFile);
        KeySlots.Opened opened = Assert.IsType<KeySlots.Opened>(slots.Open(await File.ReadAllBytesAsync(keyFile, cancellationToken), name, password));
        await File.WriteAllBytesAsync(keyFile, opened.Key, cancellationToken);
    }
}
