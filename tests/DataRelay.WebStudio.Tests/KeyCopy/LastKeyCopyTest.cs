using DataRelay.WebStudio.KeyCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.KeyCopy;

public sealed class LastKeyCopyTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayLastCopy").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A record of the last copy that cannot be read from the disk, held open
    // by another program, counts as no copy, as one that is not JSON does: the
    // page then asks for a copy. Risk: the key copy's page, the snapshot's
    // state and the assistant's tool answering 500 until the file is let go.
    [Fact]
    public void ARecordThatWillNotRead_CountsAsNoCopy()
    {
        LastKeyCopy last = LastKeyCopy.In(_folder);
        last.Remember(DateTimeOffset.UtcNow, "key");
        string path = Path.Combine(_folder, "key-copy", "last-copy.json");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(last.Read());
        }

        Assert.NotNull(last.Read());
    }
}
