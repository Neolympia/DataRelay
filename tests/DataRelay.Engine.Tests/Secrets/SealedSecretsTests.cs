using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

public sealed class SealedSecretsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-sealed-").FullName;

    private DataSeal Seal => new(_directory, new PlainKeyKeeper());

    private SealedSecrets Secrets => new(_directory, Seal);

    private string KeyFile => Path.Combine(_directory, "data.key");

    // A value saved is read back exactly, whatever it holds; tried with the
    // separators of a connection string, accented and non-Latin letters, and
    // a value of the largest size the studio accepts. A value altered on the
    // way would fail as a refused login, far from its cause.
    [Theory]
    [InlineData("Server=sql01;Database=Plant;User Id=dr;Password=a;b=c'\"d;")]
    [InlineData("Server=sql01;Password=pàssword-日本語")]
    [InlineData("LONG")]
    public void AValue_IsReadBackExactly(string value)
    {
        string saved = value == "LONG" ? new string('x', 16 * 1024) : value;

        Secrets.Save("PlantDb", TestCredential.Of(saved));

        Assert.Equal(SealedState.Sealed, Secrets.StateOf("PlantDb"));
        Assert.Equal(saved, Secrets.Open("PlantDb").Value!.Connection.Reveal());
    }

    // A credential is read back with the provider it was set for, and a file
    // that opens under the key but does not say its provider, as one holding
    // the bare connection string, reads as unreadable, with no value. A
    // provider guessed for it would send its stations' procedures to a kind of
    // database nobody chose.
    [Fact]
    public void ACredential_KeepsItsProvider_AndOneWithoutIsUnreadable()
    {
        Secrets.Save("PlantDb", new Credential("Other", new Secret("Server=sql01")));
        SealedSecrets.SealedIn(_directory, Seal).Write(SealedSecrets.FilePrefix + "BARE", Encoding.UTF8.GetBytes("Server=sql01"));

        Assert.Equal("Other", Secrets.Open("PlantDb").Value!.Provider);
        Assert.Equal((SealedState.Unreadable, null), Secrets.Open("Bare"));
    }

    // The file holds the value encrypted: neither its UTF-8 nor its UTF-16
    // form appears in the bytes. A value in clear in the data folder would go
    // with every copy of the folder, which is what this store exists to
    // prevent.
    [Fact]
    public void TheFile_DoesNotHoldTheValue()
    {
        const string Value = "Server=sql01;Password=UnaPasswordRiconoscibile";

        Secrets.Save("PlantDb", TestCredential.Of(Value));

        byte[] file = File.ReadAllBytes(Assert.Single(Directory.GetFiles(_directory, "*.sealed")));
        Assert.Equal(-1, file.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Value)));
        Assert.Equal(-1, file.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Value)));
    }

    // A file that will not open reads as unreadable, never as an exception or
    // as a value; tried with bytes never written here, an empty file, one bit
    // changed in a real file, and a real file under a key that has since
    // changed. An exception here would stop the whole program at start for one
    // station's credential, and an altered value read as good would connect a
    // station to whatever the alteration says.
    [Theory]
    [InlineData("garbage")]
    [InlineData("empty")]
    [InlineData("bitChanged")]
    [InlineData("otherKey")]
    public void AFileThatWillNotOpen_IsUnreadable(string kind)
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        string file = Assert.Single(Directory.GetFiles(_directory, "*.sealed"));
        switch (kind)
        {
            case "garbage":
                File.WriteAllBytes(file, [1, 2, 3]);
                break;
            case "empty":
                File.WriteAllBytes(file, []);
                break;
            case "bitChanged":
                byte[] changed = File.ReadAllBytes(file);
                changed[^1] ^= 1;
                File.WriteAllBytes(file, changed);
                break;
            default:
                File.WriteAllBytes(KeyFile, RandomNumberGenerator.GetBytes(32));
                break;
        }

        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
        Assert.Null(Secrets.Open("PlantDb").Value);
    }

    // One credential's file copied over another's does not open: each file is
    // tied to its own name. Whoever can write to the folder could otherwise
    // point a station at the database of another credential without knowing
    // either password.
    [Fact]
    public void AFileMovedToAnotherName_IsUnreadable()
    {
        Secrets.Save("Line1", TestCredential.Of("Server=one"));
        Secrets.Save("Line2", TestCredential.Of("Server=two"));
        string[] files = Directory.GetFiles(_directory, "*LINE1*");

        File.Copy(Assert.Single(files), files[0].Replace("LINE1", "LINE2", StringComparison.Ordinal), overwrite: true);

        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("Line2"));
        Assert.Equal("Server=one", Secrets.Open("Line1").Value!.Connection.Reveal());
    }

    // Case does not tell names apart; tried saving as PlantDb and reading as
    // PLANTDB and plantdb. A station spelling the name differently from the
    // page would otherwise find nothing.
    [Fact]
    public void Names_DifferingInCase_AreOneCredential()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));

        Assert.Equal("Server=sql01", Secrets.Open("PLANTDB").Value!.Connection.Reveal());
        Assert.Equal("Server=sql01", Secrets.Open("plantdb").Value!.Connection.Reveal());
        Assert.Equal(["PLANTDB"], Secrets.Names());
    }

    // A credential's file is named credential- and its name in capitals,
    // whichever way it was spelt; tried with PlantDb, plantdb and Line_2. Two
    // spellings reaching two files would let a station read a value other than
    // the one set on the page.
    [Theory]
    [InlineData("PlantDb", "credential-PLANTDB.sealed")]
    [InlineData("plantdb", "credential-PLANTDB.sealed")]
    [InlineData("Line_2", "credential-LINE_2.sealed")]
    public void TheFile_IsNamedAfterTheCredential(string name, string file)
    {
        Secrets.Save(name, TestCredential.Of("Server=sql01"));

        Assert.Equal(file, Path.GetFileName(Assert.Single(Directory.GetFiles(_directory, "*.sealed"))));
    }

    // A name that Windows reserves for a device works like any other, since
    // the file's name starts with a prefix; tried with CON and NUL. Writing to
    // a file called CON would send the secret to the console.
    [Theory]
    [InlineData("CON")]
    [InlineData("NUL")]
    public void ADeviceName_IsAnOrdinaryCredential(string name)
    {
        Secrets.Save(name, TestCredential.Of("Server=sql01"));

        Assert.Equal("Server=sql01", Secrets.Open(name).Value!.Connection.Reveal());
    }

    // Only letters, digits and underscores make a name, for saving and
    // removing; tried with climbing out of the folder, separators of both
    // kinds, a space and nothing at all. Anything else could reach a file
    // outside the folder or another credential's.
    [Theory]
    [InlineData("..\\x")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("")]
    public void AName_BeyondLettersDigitsAndUnderscores_IsRefused(string name)
    {
        Assert.False(SealedSecrets.IsValidName(name));
        Assert.Throws<ArgumentException>(() => Secrets.Save(name, TestCredential.Of("Server=sql01")));
        Assert.Throws<ArgumentException>(() => Secrets.Remove(name));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    // Any other name reads as nothing kept, even with a file in the folder
    // where that name would point; tried with a space, a hyphen and a dot, each
    // beside a real credential's file copied there. A draft station naming one
    // must read as not set, not reach a file nobody could have saved.
    [Theory]
    [InlineData("a b")]
    [InlineData("a-b")]
    [InlineData("a.b")]
    public void AnInvalidName_ReadsAsNothingKept(string name)
    {
        Secrets.Save("AB", TestCredential.Of("Server=sql01"));
        File.Copy(
            Path.Combine(_directory, "credential-AB.sealed"),
            Path.Combine(_directory, $"credential-{name.ToUpperInvariant()}.sealed"));

        Assert.Equal(SealedState.Absent, Secrets.StateOf(name));
        Assert.Null(Secrets.Open(name).Value);
    }

    // The longest name allowed is 128 characters: 128 passes and 129 does not.
    // A longer one could pass here and fail at the file system, with the
    // audit log already saying it was set.
    [Fact]
    public void AName_IsAcceptedUpToItsLimit()
    {
        Assert.True(SealedSecrets.IsValidName(new string('A', SealedSecrets.MaxNameLength)));
        Assert.False(SealedSecrets.IsValidName(new string('A', SealedSecrets.MaxNameLength + 1)));
    }

    // A file in the folder that is not a credential is left out of the list;
    // tried with a name shorter than the prefix, another prefix, and a name
    // that breaks the rules, beside one real credential. The list is read at
    // every start, so a stray file must not stop the program.
    [Fact]
    public void AFileThatIsNoCredential_IsLeftOutOfTheNames()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        File.WriteAllBytes(Path.Combine(_directory, "a.sealed"), [1]);
        File.WriteAllBytes(Path.Combine(_directory, "SOMETHING_ELSE_ENTIRELY.sealed"), [1]);
        File.WriteAllBytes(Path.Combine(_directory, "credential-a-b.sealed"), [1]);

        Assert.Equal(["PLANTDB"], Secrets.Names());
    }

    // Removing takes the value away, and removing again or removing one never
    // kept does no harm; tried on a kept credential, on it again, and on one
    // never kept. A removed value still answering would run a station on what
    // somebody took away.
    [Fact]
    public void Removing_TakesTheValueAway()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));

        Secrets.Remove("PlantDb");

        Assert.Equal(SealedState.Absent, Secrets.StateOf("PlantDb"));
        Secrets.Remove("PlantDb");
        Secrets.Remove("NeverKept");
        Assert.Equal(SealedState.Absent, Secrets.StateOf("PlantDb"));
    }

    // With no keeper nothing is kept and saving says so, rather than leaving a
    // value on disk that no encryption protects.
    [Fact]
    public void WithoutAKeeper_SavingIsRefused()
    {
        var secrets = new SealedSecrets(_directory, new DataSeal(_directory, null));

        Assert.False(secrets.Available);
        Assert.Throws<PlatformNotSupportedException>(() => secrets.Save("PlantDb", TestCredential.Of("Server=sql01")));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    // Rule: the key is made by the first save and by nothing else; tried with a
    // read, a state and a list on an empty folder, then a save. Risk: a key made
    // while reading would take the place of one briefly out of reach, and lose
    // everything kept under it.
    [Fact]
    public void TheKey_IsMadeByTheFirstSave_NotByReading()
    {
        Assert.Equal(SealedState.Absent, Secrets.StateOf("PlantDb"));
        Assert.Null(Secrets.Open("PlantDb").Value);
        Assert.Empty(Secrets.Names());
        Assert.Equal(DataKeyState.Absent, Secrets.KeyState);
        Assert.False(File.Exists(KeyFile));

        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));

        Assert.Equal(DataKeyState.Usable, Secrets.KeyState);
    }

    // Rule: a key that will not open is left byte for byte as it is, a save is
    // refused, and what was kept reads as unreadable; tried with a file of the
    // wrong size and an empty one. Risk: saving over it would lose for good
    // every credential, when the fault may be temporary.
    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public void AKeyThatWillNotOpen_IsNeverReplacedBySaving(int size)
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        byte[] broken = new byte[size];
        File.WriteAllBytes(KeyFile, broken);

        Assert.Equal(DataKeyState.Unreadable, Secrets.KeyState);
        Assert.Throws<InvalidOperationException>(() => Secrets.Save("Other", TestCredential.Of("Server=sql02")));

        Assert.Equal(broken, File.ReadAllBytes(KeyFile));
        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
        Assert.Equal(SealedState.Absent, Secrets.StateOf("Other"));
    }

    // Rule: a key gone while credentials remain counts as one that will not
    // open: what is kept is unreadable, a save is refused and makes no key, and
    // only setting it all aside lets a new one be made. Risk: a save putting a
    // new key in place of one that may yet be restored, with nobody having
    // asked and nothing in the log.
    [Fact]
    public void AKeyGone_WhileCredentialsRemain_CountsAsOneThatWillNotOpen()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        File.Delete(KeyFile);

        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
        Assert.Equal(DataKeyState.Unreadable, Secrets.KeyState);
        Assert.Throws<InvalidOperationException>(() => Secrets.Save("Other", TestCredential.Of("Server=sql02")));
        Assert.False(File.Exists(KeyFile));

        Seal.SetAside(Path.Combine(_directory, "set-aside"));

        Assert.Equal(DataKeyState.Absent, Secrets.KeyState);
        Secrets.Save("Other", TestCredential.Of("Server=sql02"));
        Assert.Equal(DataKeyState.Usable, Secrets.KeyState);
    }

    // Rule: what cannot be reached is unreadable, not absent, and a key that
    // cannot be reached is out of reach, which will not open either; tried with
    // a folder standing where the key is and where a credential is, which fails
    // to read as a denied file does. Risk: a wrong permission on the data folder
    // would read as "nothing kept", sending somebody to set a credential that
    // is there, and letting the next save make a new key.
    [Theory]
    [InlineData("key")]
    [InlineData("credential")]
    public void WhatCannotBeReached_IsUnreadable(string kind)
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        string target = kind == "key" ? KeyFile : Assert.Single(Directory.GetFiles(_directory, "*.sealed"));
        File.Delete(target);
        Directory.CreateDirectory(target);

        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
        Assert.Equal(kind == "key" ? DataKeyState.OutOfReach : DataKeyState.Usable, Secrets.KeyState);
        Assert.Equal(kind == "key", Secrets.KeyState.WillNotOpen);
    }

    // Rule: a key its keeper refuses to open is unreadable, and so is what was
    // kept under it, with no exception; tried with a keeper that always refuses,
    // as on another machine. Risk: an exception here would stop the whole program
    // at start, when a restored folder is exactly when the page has to open.
    [Fact]
    public void AKeyItsKeeperRefuses_IsUnreadable()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        var elsewhere = new SealedSecrets(_directory, new DataSeal(_directory, new RefusingKeyKeeper()));

        Assert.Equal(DataKeyState.Unreadable, elsewhere.KeyState);
        Assert.Equal(SealedState.Unreadable, elsewhere.StateOf("PlantDb"));
    }

    // Rule: saving the same value under the same name twice gives two different
    // files. Risk: a repeated nonce under one key breaks AES-GCM, exposing the
    // values and letting a file be forged.
    [Fact]
    public void SavingTheSameValueTwice_GivesDifferentFiles()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));
        string file = Assert.Single(Directory.GetFiles(_directory, "*.sealed"));
        byte[] first = File.ReadAllBytes(file);

        Secrets.Save("PlantDb", TestCredential.Of("Server=sql01"));

        Assert.NotEqual(first, File.ReadAllBytes(file));
    }

    // A credential comes only from what is kept encrypted: with nothing kept
    // there is none, and a value kept is read back. Anything else answering
    // would run a station on a value nobody set on the page or with the command.
    [Fact]
    public void OnlyTheEncryptedValue_IsEverRead()
    {
        Assert.Null(Secrets.Resolve("PlantDb"));

        Secrets.Save("PlantDb", TestCredential.Of("Server=sealed"));
        Assert.Equal("Server=sealed", Secrets.Resolve("PlantDb")!.Connection.Reveal());
    }

    // A kept value that will not open gives nothing and is told apart from
    // one never set. Told as never set, it would send whoever reads the
    // reason to set a credential that is there, under a key to restore.
    [Fact]
    public void AnUnreadableValue_GivesNothingAndSaysSo()
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sealed"));
        File.WriteAllBytes(Assert.Single(Directory.GetFiles(_directory, "*.sealed")), [1, 2, 3]);

        Assert.Null(Secrets.Resolve("PlantDb"));
        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
    }

    // A kept value whose key is broken or gone gives nothing and is reported
    // as unreadable; tried with both. Reporting it as never set would send
    // whoever reads it to set a credential that is there, under a key to restore.
    [Theory]
    [InlineData("broken")]
    [InlineData("gone")]
    public void AKeyThatWillNotOpen_GivesNothing(string kind)
    {
        Secrets.Save("PlantDb", TestCredential.Of("Server=sealed"));
        if (kind == "broken")
        {
            File.WriteAllBytes(KeyFile, [1, 2, 3]);
        }
        else
        {
            File.Delete(KeyFile);
        }

        Assert.Null(Secrets.Resolve("PlantDb"));
        Assert.Equal(SealedState.Unreadable, Secrets.StateOf("PlantDb"));
    }

    // A credential set nowhere is absent, not unreadable. Told as unreadable,
    // it would send whoever reads the reason to restore a key for a value
    // nobody set.
    [Fact]
    public void AMissingCredential_IsAbsent()
    {
        Assert.Equal(SealedState.Absent, Secrets.StateOf("PlantDb"));
    }

    // The names come in ordinal order, whatever order they were saved in, so
    // the list on the page and in a terminal reads the same at each reading.
    // Risk: a list that shuffles between two readings, on a file system that
    // does not list a folder in order.
    [Fact]
    public void Names_ComeInOrdinalOrder()
    {
        foreach (string name in new[] { "b", "A_2", "a1" })
        {
            Secrets.Save(name, TestCredential.Of("Server=sql01"));
        }

        Assert.Equal(["A1", "A_2", "B"], Secrets.Names());
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
        GC.SuppressFinalize(this);
    }
}
