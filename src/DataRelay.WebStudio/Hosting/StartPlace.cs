using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Hosting;

// What a start works on: DataRelay's folders, the data key's seal and its
// keeper, and the files written under a password.
public sealed record StartPlace(string Configuration, string Data, string Protocols, string Secrets, DataSeal Seal, SlotKeeper Keeper, PasswordFiles Files)
{
    // Every sealed file's place.
    public IReadOnlyList<SealedFolder> Kept => StudioSeal.KeptIn(Configuration, Secrets, Data, Seal);
}
