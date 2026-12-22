using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Snapshot;

// A snapshot file under a real data key, in a folder of its own.
public sealed class SnapshotFileTest : IDisposable
{
    private const string Marker = "La password SQL della linea 3";

    private static readonly Secret Password = new("Forno linea 3: pressa ferma!");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelaySnapshotFile", Guid.NewGuid().ToString("N"));

    public SnapshotFileTest() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static SnapshotContent Content() => new()
    {
        MadeAt = DateTimeOffset.UnixEpoch,
        Computer = "PLANT-PC",
        Files = [new SnapshotEntry { Part = "credentials", Path = "LINE3.sealed", Content = Encoding.UTF8.GetBytes(Marker) }],
    };

    private DataSeal SealIn(string name)
    {
        DataSeal seal = TestSeal.In(Path.Combine(_root, name));
        seal.Seal([1], "make the key");
        return seal;
    }

    private static SnapshotFile FileUnder(DataSeal seal) => new(seal, PasswordFile.AtCost(SnapshotFile.PasswordHeader, CheapHashing.Iterations));

    private static void AssertSameContent(SnapshotContent expected, SnapshotContent actual)
    {
        Assert.Equal(expected.MadeAt, actual.MadeAt);
        Assert.Equal(expected.Computer, actual.Computer);
        Assert.Equal(
            expected.Files.Select(file => (file.Part, file.Path, Convert.ToHexString(file.Content))),
            actual.Files.Select(file => (file.Part, file.Path, Convert.ToHexString(file.Content))));
    }

    // Without a password a snapshot opens with the data key alone, whole, and
    // shows nothing of what it holds; neither the data key nor anything a
    // reader could take it from is in the file, with or without a password.
    // A snapshot carrying its key would open for whoever found it.
    [Fact]
    public void ASnapshot_OpensWithTheKey_AndHoldsNeitherItsContentNorTheKeyInClear()
    {
        DataSeal seal = SealIn("plant");
        SnapshotFile snapshots = FileUnder(seal);
        byte[] key = seal.KeyForCopy();

        byte[] plain = snapshots.Write(Content(), password: null);
        byte[] underPassword = snapshots.Write(Content(), Password);

        AssertSameContent(Content(), snapshots.Read(plain, password: null));
        foreach (byte[] file in new[] { plain, underPassword })
        {
            Assert.DoesNotContain(Marker, Encoding.UTF8.GetString(file), StringComparison.Ordinal);
            Assert.Equal(-1, file.AsSpan().IndexOf(key));
            Assert.Equal(-1, file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Convert.ToBase64String(key))));
        }
    }

    // A snapshot under a password opens only with it: none given is asked
    // for, one letter of difference is refused, the right one opens it; a
    // password given for a file without one is not in the way. Without the
    // layer, the password a maker chose would protect nothing; asked for
    // where none is, a snapshot could not be restored.
    [Fact]
    public void ThePassword_IsAskedOnlyWhereTheMakerChoseOne()
    {
        SnapshotFile snapshots = FileUnder(SealIn("plant"));
        byte[] underPassword = snapshots.Write(Content(), Password);
        byte[] noPassword = snapshots.Write(Content(), null);

        Assert.Equal(SnapshotRefusal.PasswordNeeded, Assert.Throws<SnapshotException>(() => snapshots.Read(underPassword, null)).Refusal);
        Assert.Equal(SnapshotRefusal.PasswordMismatch, Assert.Throws<SnapshotException>(() => snapshots.Read(underPassword, new Secret("Forno linea 3: pressa ferma?"))).Refusal);
        AssertSameContent(Content(), snapshots.Read(underPassword, Password));
        AssertSameContent(Content(), snapshots.Read(noPassword, Password));
    }

    // A snapshot opens under no other data key, its password given or not:
    // it belongs to the installation whose key sealed it, and anybody else
    // holding a copy has nothing.
    [Fact]
    public void AnotherKey_OpensNothing()
    {
        SnapshotFile plant = FileUnder(SealIn("plant"));
        SnapshotFile other = FileUnder(SealIn("other"));

        Assert.Equal(SnapshotRefusal.OtherKey, Assert.Throws<SnapshotException>(() => other.Read(plant.Write(Content(), null), null)).Refusal);
        Assert.Equal(SnapshotRefusal.OtherKey, Assert.Throws<SnapshotException>(() => other.Read(plant.Write(Content(), Password), Password)).Refusal);
    }

    // A change anywhere in a snapshot without a password is refused and
    // nothing is handed back: every byte flipped in turn. In the header it is
    // another kind of file; past it, what another key also gives. Content let
    // through altered would put a changed account or credential in place.
    [Fact]
    public void AnyByteChanged_IsRefused()
    {
        SnapshotFile snapshots = FileUnder(SealIn("plant"));
        byte[] file = snapshots.Write(Content(), null);
        int header = Encoding.ASCII.GetByteCount("DataRelay snapshot 1\n");

        for (int at = 0; at < file.Length; at++)
        {
            byte[] altered = [.. file];
            altered[at] ^= 0x40;

            SnapshotException refused = Assert.Throws<SnapshotException>(() => snapshots.Read(altered, null));
            Assert.Equal(at < header ? SnapshotRefusal.Damaged : SnapshotRefusal.OtherKey, refused.Refusal);
        }
    }

    // What is not a snapshot is told apart from a wrong key or password, so
    // nobody hunts for a key for the wrong file: tried with nothing, a file of
    // something else, a file under a password of another kind, and a
    // snapshot's password layer cut short.
    [Fact]
    public void WhatIsNotASnapshot_IsDamaged()
    {
        SnapshotFile snapshots = FileUnder(SealIn("plant"));
        byte[] underPassword = snapshots.Write(Content(), Password);
        byte[] otherKind = PasswordFile.AtCost("DataRelay other file 1\n", CheapHashing.Iterations).Write([1, 2, 3], Password);
        byte[][] others = [[], Encoding.UTF8.GetBytes("{\"not\":\"a snapshot\"}"), otherKind, underPassword[..Encoding.ASCII.GetByteCount(SnapshotFile.PasswordHeader)]];

        foreach (byte[] other in others)
        {
            Assert.Equal(SnapshotRefusal.Damaged, Assert.Throws<SnapshotException>(() => snapshots.Read(other, Password)).Refusal);
        }
    }
}
