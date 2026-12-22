using System.Security.Cryptography;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

// The handed-over key is only a file in a folder, whether systemd or a
// container hands it over, so all of this holds and is tried on every system,
// without either.
public sealed class HandedOverKeyKeeperTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-handed-").FullName;

    private string Handed => Path.Combine(_root, "credentials");

    private string Secrets => Path.Combine(_root, "secrets");

    private string Stations => Path.Combine(_root, "stations");

    private string Protector => Path.Combine(Handed, HandedOverKeyKeeper.CredentialName);

    private string DataKeyFile => Path.Combine(Secrets, DataSeal.KeyFileName);

    private DataSeal Seal => new(Secrets, new HandedOverKeyKeeper(Handed), Stations);

    // A handed-over key of exactly 32 bytes protects a data key DataRelay
    // makes in its own folder, and what is sealed opens again; the file
    // holds neither key in the clear. A key of 32 bytes refused would leave
    // a correct installation with nothing it can save; a data key equal to
    // the one handed over, or written in the clear, would make either half
    // alone enough to read everything.
    [Fact]
    public void AHandedOverKey_ProtectsADataKeyMadeHere()
    {
        byte[] handed = HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));

        byte[] sealedValue = Seal.Seal([1, 2, 3], "purpose");
        byte[] copy = Seal.KeyForCopy();

        Assert.Equal(DataKeyState.Usable, Seal.KeyState);
        Assert.Equal([1, 2, 3], Seal.Unseal(sealedValue, "purpose"));
        Assert.NotEqual(handed, copy);
        byte[] file = File.ReadAllBytes(DataKeyFile);
        Assert.False(Contains(file, copy));
        Assert.False(Contains(file, handed));
    }

    // A handed-over key that is not there or not the right size is out of
    // reach, with its reason, whether or not anything is kept yet: tried
    // with 31 and 33 bytes, no file, and no folder at all, which systemd or a
    // container can name when it had nothing to hand over. Nothing is made,
    // nothing can be set aside and saving is refused. A data key made
    // meanwhile could not be protected; one taken for lost would offer to
    // start over on a fault put right by handing the key over again.
    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(0)]
    [InlineData(-1)]
    public void AHandedOverKeyMissingOrOfAnotherSize_IsOutOfReach(int size)
    {
        foreach (bool somethingKept in new[] { false, true })
        {
            if (somethingKept)
            {
                HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
                StationFile.SealedIn(Stations, Seal).Write("line1", [1]);
            }

            if (Directory.Exists(Handed))
            {
                Directory.Delete(Handed, recursive: true);
            }

            if (size >= 0)
            {
                Directory.CreateDirectory(Handed);
            }

            if (size > 0)
            {
                File.WriteAllBytes(Protector, new byte[size]);
            }

            Assert.Equal(DataKeyState.OutOfReach, Seal.KeyState);
            Assert.NotNull(Seal.KeeperUnreachable);
            Assert.Throws<InvalidOperationException>(() => Seal.Seal([1], "purpose"));
            Assert.Throws<InvalidOperationException>(() => Seal.SetAside(Path.Combine(_root, "set-aside")));
            Assert.Equal(somethingKept, File.Exists(DataKeyFile));
            Assert.False(Directory.Exists(Path.Combine(_root, "set-aside")));
        }
    }

    // A data key's file altered by one byte, or kept under another
    // handed-over key, will not open, as DPAPI's on another computer: it reads
    // as lost, and may be set aside to start over. Taken for out of reach, it
    // would wait for a fault nobody can put right.
    [Fact]
    public void ADataKeyAlteredOrUnderAnotherHandedOverKey_WillNotOpen()
    {
        HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        StationFile.SealedIn(Stations, Seal).Write("line1", [1]);
        byte[] kept = File.ReadAllBytes(DataKeyFile);

        byte[] altered = [.. kept];
        altered[^1] ^= 1;
        File.WriteAllBytes(DataKeyFile, altered);
        Assert.Equal(DataKeyState.Unreadable, Seal.KeyState);

        File.WriteAllBytes(DataKeyFile, kept);
        HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        Assert.Equal(DataKeyState.Unreadable, Seal.KeyState);
        Assert.Null(Seal.KeeperUnreachable);
        Seal.SetAside(Path.Combine(_root, "set-aside"));
        Assert.False(File.Exists(DataKeyFile));
    }

    // A new handed-over key, as on a new machine or after the old one was
    // lost, takes the data key back from its key copy: put back, it is kept
    // under the new one and opens everything kept, and the old handed-over
    // key opens it no more. Otherwise losing the handed-over key would lose
    // the installation, key copy or not.
    [Fact]
    public void AKeyCopy_IsPutBackUnderANewHandedOverKey()
    {
        HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        StationFile.SealedIn(Stations, Seal).Write("line1", [1]);
        byte[] copy = Seal.KeyForCopy();
        byte[] old = File.ReadAllBytes(Protector);

        HandOver(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        Assert.True(Seal.PutBack(copy, Path.Combine(_root, "set-aside"), [StationFile.SealedIn(Stations, Seal)]));

        Assert.Equal(DataKeyState.Usable, Seal.KeyState);
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(Stations, Seal).Open("line1").State);
        HandOver(old);
        Assert.Equal(DataKeyState.Unreadable, Seal.KeyState);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private byte[] HandOver(byte[] key)
    {
        Directory.CreateDirectory(Handed);
        File.WriteAllBytes(Protector, key);
        return key;
    }

    private static bool Contains(byte[] file, byte[] key) =>
        file.AsSpan().IndexOf(key) >= 0;
}
