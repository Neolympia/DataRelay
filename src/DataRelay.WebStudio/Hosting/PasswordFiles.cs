using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Hosting;

// The files the studio writes under a password, each with the cost of the
// hashing that slows down whoever guesses it. The program writes them at
// the full cost; a cheaper one is for tests alone, which would otherwise pay it
// on every copy they write.
public sealed record PasswordFiles(PasswordFile KeyCopy, PasswordFile Snapshot, KeySlots Slots)
{
    public static PasswordFiles FullCost { get; } = new(KeyCopyFile.Password, SnapshotFile.Password, new KeySlots());
}
