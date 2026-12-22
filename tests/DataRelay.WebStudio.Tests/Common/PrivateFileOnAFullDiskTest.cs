using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// PrivateFile on a volume filled to the last byte (FullVolume).
public sealed class PrivateFileOnAFullDiskTest(FullVolume volume) : IClassFixture<FullVolume>
{
    // On a full disk a replace fails with the disk's own error and changes
    // nothing: the file keeps what it held and nothing is left beside it,
    // half written or not; once there is room again the same replace goes
    // through. Tried with 64 KB, more than a file's own record on the disk
    // holds. Risk: a snapshot put in place or a key copy's mark lost to half a
    // file, or pieces of failed writes left to fill the disk further.
    [Fact]
    public void Replace_OnAFullDisk_FailsAndLeavesTheFileAsItWas()
    {
        volume.SkipWhenAbsent();
        string folder = Directory.CreateDirectory(Path.Combine(volume.Root, "private")).FullName;
        string file = Path.Combine(folder, "a.json");
        byte[] large = new byte[64 * 1024];
        PrivateFile.Replace(file, stream => stream.Write([1, 2, 3]));

        volume.Fill();
        try
        {
            Assert.Throws<IOException>(() => PrivateFile.Replace(file, stream => stream.Write(large)));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
            Assert.Equal([file], Directory.GetFiles(folder));
        }
        finally
        {
            volume.Free();
        }

        PrivateFile.Replace(file, stream => stream.Write(large));
        Assert.Equal(large, File.ReadAllBytes(file));
    }
}
