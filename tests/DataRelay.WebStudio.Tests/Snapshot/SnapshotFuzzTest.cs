using System.Text;
using CsCheck;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Snapshot;

// A snapshot comes back from a shelf, a mail or a USB stick: its bytes can be
// anything, and its content anything its maker's key sealed.
[Collection(PropertyTests.Name)]
public sealed class SnapshotFuzzTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-snapshot-fuzz-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static SnapshotContent Content() => new()
    {
        MadeAt = DateTimeOffset.UnixEpoch,
        Computer = "PLANT-PC",
        Files =
        [
            new SnapshotEntry { Part = "credentials", Path = "LINE3.sealed", Content = [1, 2, 3] },
            new SnapshotEntry { Part = "stations", Path = "line3.json", Content = Encoding.UTF8.GetBytes("{}") },
        ],
    };

    // Whatever bytes a snapshot file holds, edited from real ones with and
    // without a password, reading it gives its content or a SnapshotException
    // saying why not, and nothing else. Any other exception would reach the
    // person restoring as an error with no reason, where the page has one to
    // show for each refusal.
    [Fact]
    public void AnySnapshotFile_IsReadOrRefusedWithAReason()
    {
        DataSeal seal = TestSeal.In(_root);
        var snapshots = new SnapshotFile(seal, CheapHashing.Snapshot);
        var password = new Secret("Forno linea 3: pressa ferma!");

        ByteFuzz.Edited(snapshots.Write(Content(), password: null), snapshots.Write(Content(), password)).Sample(file =>
        {
            Assert.True(Record.Exception(() => snapshots.Read(file, password)) is null or SnapshotException);
        }, iter: 500);
    }

    // A content whose list of files holds a null is no content: the nullable
    // annotations the reader respects hold for the properties, not for a
    // list's items. Taken as one, the null would be found halfway through
    // putting the snapshot in place, the folder half written.
    [Fact]
    public void AContentWithANullFile_IsNone()
    {
        string json = Encoding.UTF8.GetString(Content().ToBytes()).Replace("]}", ",null]}", StringComparison.Ordinal);

        Assert.Null(SnapshotContent.From(Encoding.UTF8.GetBytes(json)));
    }

    // Whatever JSON a snapshot's content holds once opened, it reads as no
    // content, or as one with a computer, a list of files, and each file with
    // its part, its path and its bytes. A null among them would be found only
    // halfway through putting the snapshot in place, the folder half written.
    [Fact]
    public void AnyContent_IsNoneOrWhole()
    {
        string json = Encoding.UTF8.GetString(Content().ToBytes());

        JsonFuzz.Edited([json]).Sample(text =>
        {
            if (SnapshotContent.From(Encoding.UTF8.GetBytes(text)) is { } content)
            {
                Assert.NotNull(content.Computer);
                Assert.All(content.Files, file => Assert.False(file is null || file.Part is null || file.Path is null || file.Content is null));
            }
        }, iter: 3000);
    }
}
