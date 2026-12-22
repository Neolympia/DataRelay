using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Tests.Access;

// The cost the tests hash new passwords and write key copies, snapshots and
// key slots at. The full cost, paid by every account they create, every
// sign-in and every copy, is a large share of their time; what it protects is
// checked at the full cost by PasswordHasherTest, UserStoreTest,
// KeyCopyApiTest, SnapshotApiTest and KeySlotsTest.
internal static class CheapHashing
{
    public const int Iterations = 1_000;

    public static PasswordFile ForKeyCopy { get; } = PasswordFile.AtCost(KeyCopyFile.Header, Iterations);

    public static PasswordFile Snapshot { get; } = PasswordFile.AtCost(SnapshotFile.PasswordHeader, Iterations);

    public static KeySlots KeySlots { get; } = new(PasswordFile.AtCost(KeySlots.SlotHeader, Iterations));

    public static PasswordFiles Files { get; } = new(ForKeyCopy, Snapshot, KeySlots);
}
