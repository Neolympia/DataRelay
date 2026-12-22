using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

// ReplacedFile on a volume filled to the last byte (FullVolume).
public sealed class ReplacedFileOnAFullDiskTest(FullVolume volume) : IClassFixture<FullVolume>
{
    // On a full disk a save fails with the disk's own error and changes
    // nothing: the file keeps what it held and nothing is left beside it,
    // half written or not; once there is room again the same save goes
    // through. Tried with 64 KB, more than a file's own record on the disk
    // holds. Risk: a station, a credential or the data key lost to half a
    // file, or pieces of failed saves left to fill the disk further.
    [Fact]
    public void Write_OnAFullDisk_FailsAndLeavesTheFileAsItWas()
    {
        volume.SkipWhenAbsent();
        string folder = Directory.CreateDirectory(Path.Combine(volume.Root, "replaced")).FullName;
        string file = Path.Combine(folder, "a.sealed");
        byte[] large = new byte[64 * 1024];
        ReplacedFile.Write(file, [1, 2, 3]);

        volume.Fill();
        try
        {
            Assert.Throws<IOException>(() => ReplacedFile.Write(file, large));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
            Assert.Equal([file], Directory.GetFiles(folder));
        }
        finally
        {
            volume.Free();
        }

        ReplacedFile.Write(file, large);
        Assert.Equal(large, File.ReadAllBytes(file));
    }
}
