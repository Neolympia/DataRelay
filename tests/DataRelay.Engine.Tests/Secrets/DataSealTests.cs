using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

public sealed class DataSealTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-seal-").FullName;

    private string Secrets => Path.Combine(_root, "secrets");

    // Stations alone are enough for a lost key to count as a fault: with a key
    // that can be made, a key file gone while only the stations' folder holds
    // anything is unreadable, not absent. Tried the other way with both folders
    // empty. A key made anew by the next save would lose those stations for good.
    [Fact]
    public void AKeyGone_WithStationsKept_IsUnreadable()
    {
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        var seal = new DataSeal(Secrets, new PlainKeyKeeper(), stations);
        Assert.Equal(DataKeyState.Absent, seal.KeyState);

        StationFile.SealedIn(stations, seal).Write("line1", [1]);
        File.Delete(Path.Combine(Secrets, "data.key"));

        Assert.Equal(DataKeyState.Unreadable, seal.KeyState);
    }

    // A kept folder that cannot be listed counts as holding something, so a
    // key gone is lost, never absent, and no new one is made; tried with a
    // file where the folder should be. Taken for empty, the next save would
    // make a key that opens nothing of what the folder holds.
    [Fact]
    public void AKeyGone_WithAFolderThatCannotBeListed_IsUnreadable()
    {
        string stations = Path.Combine(_root, "stations");
        File.WriteAllBytes(stations, [1]);
        var seal = new DataSeal(Secrets, new PlainKeyKeeper(), stations);

        Assert.Equal(DataKeyState.Unreadable, seal.KeyState);
        Assert.Throws<InvalidOperationException>(() => seal.Seal([1], "purpose"));
    }

    // A key file that is there but cannot be read, held by another program or
    // with a folder in its place that refuses to be read as a file, is out of
    // reach; one that reads but does not open, altered bytes, is lost. Either
    // way a save is refused and the file stays as it was, and once the fault
    // goes the key opens again with no restart. Calling an unreadable file lost
    // would send whoever reads the page to start over, or to a key copy,
    // when giving access would do; replacing it would lose everything kept.
    [Theory]
    [InlineData("held", DataKeyState.OutOfReach)]
    [InlineData("folder", DataKeyState.OutOfReach)]
    [InlineData("altered", DataKeyState.Unreadable)]
    public void AKeyThereButNotReadable_IsOutOfReach_AndNotLost(string fault, DataKeyState expected)
    {
        (DataSeal seal, _, _) = KeptInThreePlaces();
        string keyFile = Path.Combine(Secrets, "data.key");
        byte[] working = File.ReadAllBytes(keyFile);
        byte[] faulty = working;
        FileStream? held = null;
        switch (fault)
        {
            case "held":
                held = new FileStream(keyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
            case "folder":
                File.Delete(keyFile);
                Directory.CreateDirectory(keyFile);
                break;
            default:
                faulty = [1, 2, 3];
                File.WriteAllBytes(keyFile, faulty);
                break;
        }

        Assert.Equal(expected, seal.KeyState);
        Assert.Throws<InvalidOperationException>(() => seal.Seal([1], "purpose"));

        held?.Dispose();
        if (fault == "folder")
        {
            Assert.Empty(Directory.GetFileSystemEntries(keyFile));
            Directory.Delete(keyFile);
        }
        else
        {
            Assert.Equal(faulty, File.ReadAllBytes(keyFile));
        }

        File.WriteAllBytes(keyFile, working);
        Assert.Equal(DataKeyState.Usable, seal.KeyState);
    }

    // A key whose drive is not on this computer, unplugged or a share out of
    // reach, is out of reach even with nothing kept beside it; on a drive that
    // is there, the same absence is a key not made yet. Tried with the last
    // free drive letter. Calling it absent would let a save make a new key in
    // its place; calling it lost would send someone to start over for an
    // unplugged disk.
    [Fact]
    public void AKeyOnADriveNotThere_IsOutOfReach()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Only Windows names drives by letter.");
        string? missing = Enumerable.Range('D', 23).Reverse().Select(letter => $"{(char)letter}:\\").FirstOrDefault(root => !Directory.Exists(root));
        Assert.SkipWhen(missing is null, "Every drive letter is taken.");

        Assert.Equal(DataKeyState.OutOfReach, new DataSeal(Path.Combine(missing, "datarelay"), new PlainKeyKeeper()).KeyState);
        Assert.Equal(DataKeyState.Absent, new DataSeal(Secrets, new PlainKeyKeeper()).KeyState);
    }

    // A key out of reach can be set aside like a lost one: everything kept and
    // the key move, and the next save makes a new key. Tried with a keeper that
    // is refused the key. Someone who cannot get access back would otherwise
    // have no way out but moving files by hand.
    [Fact]
    public void AKeyOutOfReach_IsSetAsideLikeALostOne()
    {
        (_, string stations, string data) = KeptInThreePlaces();
        var refused = new DataSeal(Secrets, new RefusedKeyKeeper(), stations, data);
        Assert.Equal(DataKeyState.OutOfReach, refused.KeyState);
        string destination = Path.Combine(_root, "set-aside");

        refused.SetAside(destination);

        Assert.True(File.Exists(Path.Combine(destination, "1-secrets", "data.key")));
        Assert.True(File.Exists(Path.Combine(destination, "2-stations", "line1.sealed")));
        Assert.True(File.Exists(Path.Combine(destination, "3-data", "users.sealed")));
        var fresh = new DataSeal(Secrets, new PlainKeyKeeper(), stations, data);
        fresh.Seal([1], "purpose");
        Assert.Equal(DataKeyState.Usable, fresh.KeyState);
    }

    // When two processes make the first key at once, one wins and both use its key:
    // tried with another process's key appearing just before this one's is stored.
    // The loser's key would otherwise be used for what it seals, and that would
    // never open again, with the original perhaps already deleted by an import.
    [Fact]
    public void TheFirstKeyMadeTwiceAtOnce_IsOneKey()
    {
        var seal = new DataSeal(Secrets, new RivalKeyKeeper(Path.Combine(Secrets, "data.key")));

        byte[] sealedValue = seal.Seal([1, 2, 3], "purpose");

        Assert.Equal(new byte[32], File.ReadAllBytes(Path.Combine(Secrets, "data.key")));
        Assert.Equal([1, 2, 3], new DataSeal(Secrets, new PlainKeyKeeper()).Unseal(sealedValue, "purpose"));
    }

    // Starting over moves every sealed file of every kept folder, then the key,
    // into one folder per place with a list naming the places, and leaves the
    // key absent so the next save makes one; any other file stays where it was.
    // Tried with a credential, a station and an account file, beside a text
    // file and the audit log's folder. A file left behind would keep the key
    // unreadable for ever; one of another kind taken away would lose what never
    // depended on the key.
    [Fact]
    public void SettingAside_MovesWhatIsKeptAndTheKey_AndNothingElse()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        File.WriteAllText(Path.Combine(data, "notes.txt"), "kept");
        Directory.CreateDirectory(Path.Combine(data, "audit"));
        File.WriteAllText(Path.Combine(data, "audit", "2026-11.log"), "kept");
        File.WriteAllBytes(Path.Combine(Secrets, "data.key"), [1, 2, 3]);
        string destination = Path.Combine(_root, "set-aside");

        seal.SetAside(destination);

        Assert.Equal(DataKeyState.Absent, seal.KeyState);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(destination, "1-secrets", "data.key")));
        Assert.True(File.Exists(Path.Combine(destination, "1-secrets", "credential-PLANTDB.sealed")));
        Assert.True(File.Exists(Path.Combine(destination, "2-stations", "line1.sealed")));
        Assert.True(File.Exists(Path.Combine(destination, "3-data", "users.sealed")));
        Assert.Equal(
            [$"1-secrets: {Secrets}", $"2-stations: {stations}", $"3-data: {data}"],
            File.ReadAllLines(Path.Combine(destination, DataSeal.PlacesFile)));
        Assert.Equal([Path.Combine(data, "notes.txt")], new[] { Secrets, stations, data }.SelectMany(Directory.GetFiles));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(data, "audit", "2026-11.log")));
        seal.Seal([1], "purpose");
        Assert.Equal(DataKeyState.Usable, seal.KeyState);
    }

    // Only a key that will not open is set aside: refused with none yet and with
    // one that opens, leaving every file in place and making no folder. Setting
    // aside a working key would lose everything kept under it for good.
    [Fact]
    public void OnlyAKeyThatWillNotOpen_IsSetAside()
    {
        var seal = new DataSeal(Secrets, new PlainKeyKeeper());
        string destination = Path.Combine(_root, "set-aside");
        Assert.Throws<InvalidOperationException>(() => seal.SetAside(destination));

        (DataSeal working, _, string data) = KeptInThreePlaces();
        Assert.Throws<InvalidOperationException>(() => working.SetAside(destination));

        Assert.False(Directory.Exists(destination));
        Assert.True(File.Exists(Path.Combine(Secrets, "data.key")));
        Assert.True(File.Exists(Path.Combine(data, "users.sealed")));
    }

    // What the caller moves first runs only for a key that will not open, and
    // before anything kept is moved: with a key that opens it does not run,
    // and with a lost one it finds the station still in place. Run for a
    // working key, it would move the audit log away from the key that opens
    // it; run after, it would find its files gone with the rest.
    [Fact]
    public void WhatGoesFirst_RunsOnlyForAKeyThatWillNotOpen_BeforeTheRest()
    {
        (DataSeal seal, string stations, _) = KeptInThreePlaces();
        string station = Path.Combine(stations, "line1.sealed");
        bool ran = false;
        Assert.Throws<InvalidOperationException>(() => seal.SetAside(Path.Combine(_root, "first"), () => ran = true));
        Assert.False(ran);

        File.WriteAllBytes(Path.Combine(Secrets, "data.key"), [1, 2, 3]);
        bool stationThere = false;
        seal.SetAside(Path.Combine(_root, "second"), () => stationThere = File.Exists(station));

        Assert.True(stationThere);
        Assert.False(File.Exists(station));
    }

    // Many contents opened with one reading of the key give one value each:
    // one sealed for the purpose opens, while one sealed for another purpose,
    // one altered and an empty one are null; with a key that will not open
    // the answer is null as a whole. Without that whole null a key that will
    // not open would make every line of a file look damaged.
    [Fact]
    public void UnsealingEach_OpensWhatIsSealedForThePurpose_AndNothingWithoutTheKey()
    {
        (DataSeal seal, _, _) = KeptInThreePlaces();
        byte[] mine = seal.Seal([1], "purpose");
        byte[] another = seal.Seal([2], "another");
        byte[] altered = [.. mine];
        altered[^1] ^= 1;

        byte[]?[]? opened = seal.UnsealEach([mine, another, altered, []], "purpose");

        Assert.NotNull(opened);
        Assert.Equal([1], opened[0]);
        Assert.Equal([null, null, null], opened[1..]);
        File.WriteAllBytes(Path.Combine(Secrets, "data.key"), [1, 2, 3]);
        Assert.Null(seal.UnsealEach([mine], "purpose"));
    }

    // The key is moved last: with a file that cannot be moved, the key stays,
    // still unreadable, and setting aside again into another folder finishes
    // the work. Moving the key first would leave files no key will ever open
    // beside a new key, with no sign that anything was lost.
    [Fact]
    public void ASettingAsideCutShort_LeavesTheKey_AndCanBeDoneAgain()
    {
        (DataSeal seal, _, _) = KeptInThreePlaces();
        File.WriteAllBytes(Path.Combine(Secrets, "data.key"), [1, 2, 3]);
        string first = Path.Combine(_root, "first");
        Directory.CreateDirectory(Path.Combine(first, "2-stations"));
        File.WriteAllText(Path.Combine(first, "2-stations", "line1.sealed"), "in the way");

        Assert.Throws<IOException>(() => seal.SetAside(first));

        Assert.True(File.Exists(Path.Combine(Secrets, "data.key")));
        Assert.Equal(DataKeyState.Unreadable, seal.KeyState);
        seal.SetAside(Path.Combine(_root, "second"));
        Assert.Equal(DataKeyState.Absent, seal.KeyState);
    }

    // The key handed to a key copy opens what is on the disk in each
    // folder of sealed files (a credential, a station, an account file), while
    // a random key of the same size opens none of them and no key opens a
    // folder with nothing sealed; the key in use and the copy's key share a
    // name, and the random key's differs. A key put back without opening the
    // files, or a copy taken as current with another key, would lose for good
    // everything kept.
    [Fact]
    public void TheKeyForACopy_OpensWhatIsKept_AndIsNamedAsTheKeyInUse()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        byte[] key = seal.KeyForCopy();
        byte[] other = System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes);
        SealedFolder[] folders = [new(Secrets, "credential", seal), StationFile.SealedIn(stations, seal), new(data, "access", seal)];
        var empty = new SealedFolder(Path.Combine(_root, "empty"), "access", seal);

        Assert.All(folders, folder => Assert.True(folder.OpensWith(key)));
        Assert.All(folders, folder => Assert.False(folder.OpensWith(other)));
        Assert.False(empty.OpensWith(key));
        Assert.Equal(DataSeal.IdOf(key), seal.KeyId);
        Assert.NotEqual(DataSeal.IdOf(other), seal.KeyId);
    }

    // With a key handed over, a key copy carries the data key DataRelay made,
    // named as the key in use, never the key handed over to protect it; with
    // no keeper there is no key and no name. A copy of the handed-over key
    // would open nothing kept, and would give away what protects the data
    // key wherever the copy goes.
    [Fact]
    public void AKeyCopy_CarriesTheDataKey_NotTheOneHandedOver()
    {
        string handedOver = Path.Combine(_root, "credentials");
        Directory.CreateDirectory(handedOver);
        byte[] given = System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes);
        File.WriteAllBytes(Path.Combine(handedOver, HandedOverKeyKeeper.CredentialName), given);
        var seal = new DataSeal(Secrets, new HandedOverKeyKeeper(handedOver));

        byte[] copied = seal.KeyForCopy();
        Assert.NotEqual(given, copied);
        Assert.Equal(DataSeal.IdOf(copied), seal.KeyId);
        Assert.Null(new DataSeal(Secrets, keeper: null).KeyId);
    }

    // A key copy's key takes the place of one that will not open, lost
    // (altered bytes) or out of reach (refused to this account): afterwards a
    // credential, a station and an account file open again, and the old key
    // is in the destination with its bytes. A key written over the old one
    // would leave nothing to go back to if the copy turned out wrong.
    [Theory]
    [InlineData("lost")]
    [InlineData("out of reach")]
    public void ACopysKey_TakesThePlaceOfOneThatWillNotOpen_AndTheOldOneIsSetAside(string fault)
    {
        (DataSeal working, string stations, string data) = KeptInThreePlaces();
        byte[] key = working.KeyForCopy();
        string keyFile = Path.Combine(Secrets, "data.key");
        DataSeal seal = working;
        if (fault == "lost")
        {
            File.WriteAllBytes(keyFile, [1, 2, 3]);
        }
        else
        {
            seal = new DataSeal(Secrets, new RefusedKeyKeeper(), stations, data);
        }

        byte[] old = File.ReadAllBytes(keyFile);
        string destination = Path.Combine(_root, "set-aside");

        Assert.True(seal.PutBack(key, destination, Kept(seal, stations, data)));

        Assert.Equal(old, File.ReadAllBytes(Path.Combine(destination, "data.key")));
        var reopened = new DataSeal(Secrets, new PlainKeyKeeper(), stations, data);
        Assert.Equal(DataKeyState.Usable, reopened.KeyState);
        Assert.Equal("Server=sql01", new SealedSecrets(Secrets, reopened).Open("PlantDb").Value?.Connection.Reveal());
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(stations, reopened).Open("line1").State);
        Assert.Equal(SealedState.Sealed, new SealedFolder(data, "access", reopened).Open("users").State);
    }

    // A key that opens nothing kept is refused, with the key file as it was
    // and no destination made: tried with a random key of the right size, one
    // of half the size, and the right key with nothing sealed left on the
    // disk. Put in place, any of them would lose for good everything kept
    // under the old key, which may yet open again.
    [Fact]
    public void AKeyThatOpensNothingKept_IsNotPutBack()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        byte[] key = seal.KeyForCopy();
        string keyFile = Path.Combine(Secrets, "data.key");
        File.WriteAllBytes(keyFile, [1, 2, 3]);
        string destination = Path.Combine(_root, "set-aside");
        SealedFolder[] kept = Kept(seal, stations, data);

        Assert.False(seal.PutBack(System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes), destination, kept));
        Assert.False(seal.PutBack(key[..16], destination, kept));
        Assert.False(seal.PutBack(key, destination, [new SealedFolder(Path.Combine(_root, "empty"), "access", seal)]));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(keyFile));
        Assert.False(Directory.Exists(destination));
    }

    // Only a key that will not open, with its keeper within reach, is put
    // back: refused with one that opens, with none yet, and while the key
    // handed over to protect it is not there, leaving the key file as it
    // was. Replacing a working key, even with a copy of itself, is a change
    // nobody asked for; with nothing to protect it, the copy's key could not
    // be kept, and the old one would already have been moved away.
    [Fact]
    public void OnlyAKeyThatWillNotOpen_IsPutBack()
    {
        (DataSeal working, string stations, string data) = KeptInThreePlaces();
        byte[] key = working.KeyForCopy();
        byte[] inUse = File.ReadAllBytes(Path.Combine(Secrets, "data.key"));
        string destination = Path.Combine(_root, "set-aside");
        string handedOver = Path.Combine(_root, "credentials");
        Directory.CreateDirectory(handedOver);
        var handed = new DataSeal(Secrets, new HandedOverKeyKeeper(handedOver), stations, data);

        Assert.Throws<InvalidOperationException>(() => working.PutBack(key, destination, Kept(working, stations, data)));
        Assert.Throws<InvalidOperationException>(() => new DataSeal(Path.Combine(_root, "new"), new PlainKeyKeeper()).PutBack(key, destination, []));
        Assert.Throws<InvalidOperationException>(() => handed.PutBack(key, destination, Kept(handed, stations, data)));

        Assert.Equal(inUse, File.ReadAllBytes(Path.Combine(Secrets, "data.key")));
        Assert.False(Directory.Exists(destination));
    }

    // A key copy's key takes the place of a key that opens, or of none yet:
    // what was kept under the one in use goes into the destination, one
    // folder per place, after the caller's own move, and the old key with
    // it; the copy's key is then the one in use. Tried with a credential, a
    // station and an account file, and with a folder that has no key yet. A
    // fresh installation becomes the copy's this way, and nothing of what it
    // made is deleted.
    [Fact]
    public void AKeyCopysKey_TakesThePlaceOfTheKeyInUse_WithWhatWasKeptSetAside()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        byte[] copy = System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes);
        byte[] old = File.ReadAllBytes(Path.Combine(Secrets, "data.key"));
        string destination = Path.Combine(_root, "set-aside");
        bool firstRan = false;

        Assert.True(seal.Replace(copy, destination, () => firstRan = true));

        Assert.True(firstRan);
        Assert.Equal(DataSeal.IdOf(copy), seal.KeyId);
        Assert.Equal(old, File.ReadAllBytes(Path.Combine(destination, "1-secrets", "data.key")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(destination, "1-secrets")).Length);
        Assert.True(File.Exists(Path.Combine(destination, "2-stations", "line1" + DataSeal.Extension)));
        Assert.True(File.Exists(Path.Combine(destination, "3-data", "users" + DataSeal.Extension)));
        Assert.Empty(Directory.GetFiles(stations));
        Assert.Empty(Directory.GetFiles(data));

        var fresh = new DataSeal(Path.Combine(_root, "fresh"), new PlainKeyKeeper());
        Assert.True(fresh.Replace(copy, Path.Combine(_root, "fresh-aside")));
        Assert.Equal(DataSeal.IdOf(copy), fresh.KeyId);
    }

    // The key in use is not replaced with itself: nothing moves, no
    // destination is made, and the answer says so. A restore given the copy
    // of the key already in use would otherwise set aside everything kept
    // under it.
    [Fact]
    public void TheKeyInUse_IsNotReplacedWithItself()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        string destination = Path.Combine(_root, "set-aside");

        Assert.False(seal.Replace(seal.KeyForCopy(), destination));

        Assert.False(Directory.Exists(destination));
        Assert.Single(Directory.GetFiles(stations));
        Assert.Single(Directory.GetFiles(data));
    }

    // A key that will not open and a key of the wrong size are refused, with
    // the key file as it was and no destination made. The first is put back
    // or set aside, never replaced unseen; the second would seal nothing.
    [Fact]
    public void OnlyAKeyThatOpensOrIsAbsent_IsReplaced()
    {
        (DataSeal working, _, _) = KeptInThreePlaces();
        byte[] copy = System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes);
        string destination = Path.Combine(_root, "set-aside");
        string keyFile = Path.Combine(Secrets, "data.key");
        byte[] inUse = File.ReadAllBytes(keyFile);

        Assert.Throws<InvalidOperationException>(() => working.Replace(copy[..16], destination));
        Assert.Equal(inUse, File.ReadAllBytes(keyFile));
        File.WriteAllBytes(keyFile, [1, 2, 3]);
        Assert.Throws<InvalidOperationException>(() => working.Replace(copy, destination));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(keyFile));
        Assert.False(Directory.Exists(destination));
    }

    private SealedFolder[] Kept(DataSeal seal, string stations, string data) =>
        [new(Secrets, "credential", seal), StationFile.SealedIn(stations, seal), new(data, "access", seal)];

    // A credential in the key's folder, a station and an account file, under a
    // key that opens.
    private (DataSeal Seal, string Stations, string Data) KeptInThreePlaces()
    {
        string stations = Path.Combine(_root, "stations");
        string data = Path.Combine(_root, "data");
        Directory.CreateDirectory(stations);
        Directory.CreateDirectory(data);
        var seal = new DataSeal(Secrets, new PlainKeyKeeper(), stations, data);
        new SealedSecrets(Secrets, seal).Save("PlantDb", TestCredential.Of("Server=sql01"));
        StationFile.SealedIn(stations, seal).Write("line1", [1]);
        new SealedFolder(data, "access", seal).Write("users", [1]);
        return (seal, stations, data);
    }

    // A key password is drawn from the data key and its use alone: the same
    // for the same key and use, read twice and once with the key handed in
    // as a key copy hands it; another for another use or another key;
    // and neither the key nor its plain bytes. One that changed at a restart
    // would lock DataRelay out of its own private keys, and one shared by two
    // uses would give both away with either.
    [Fact]
    public void APassword_IsTheKeysAndTheUsesAlone()
    {
        var seal = new DataSeal(Secrets, new PlainKeyKeeper());
        string certificates = seal.PasswordFor("Certificates")!.Reveal();
        byte[] key = File.ReadAllBytes(Path.Combine(Secrets, "data.key"));

        Assert.Equal(certificates, seal.PasswordFor("Certificates")!.Reveal());
        Assert.Equal(certificates, new DataSeal(Secrets, new PlainKeyKeeper()).PasswordFor("Certificates")!.Reveal());
        Assert.Equal(certificates, DataSeal.PasswordWith(key, "Certificates").Reveal());
        Assert.NotEqual(certificates, seal.PasswordFor("HTTPS")!.Reveal());
        Assert.NotEqual(certificates, DataSeal.PasswordWith(new byte[DataKey.SizeInBytes], "Certificates").Reveal());
        Assert.NotEqual(Convert.ToBase64String(key), certificates);
    }

    // No password is drawn without a key that opens, whether nothing keeps
    // one or the one kept is refused: any other password would make keys that
    // the key, once back, could not open.
    [Fact]
    public void WithoutAKeyThatOpens_ThereIsNoPassword()
    {
        new DataSeal(Secrets, new PlainKeyKeeper()).Seal([1], "something kept");

        Assert.Null(new DataSeal(Secrets, keeper: null).PasswordFor("Certificates"));
        Assert.Null(new DataSeal(Secrets, new RefusedKeyKeeper()).PasswordFor("Certificates"));
    }

    // A key whose keeper waits for a password reads as locked: neither lost
    // (so it can never be set aside, nor met by starting over) nor open (so
    // nothing is sealed, opened or drawn from it), and once unlocked it opens
    // what it sealed before. Taken for lost, it would offer to throw away a
    // plant's every station because nobody had typed a password yet.
    [Fact]
    public void ALockedKey_IsNeitherLostNorOpen_AndOpensOnceUnlocked()
    {
        var keeper = new LockingKeyKeeper();
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        var seal = new DataSeal(Secrets, keeper, stations);
        byte[] sealedValue = seal.Seal([1, 2, 3], "purpose");
        keeper.Locked = true;

        Assert.Equal(DataKeyState.Locked, seal.KeyState);
        Assert.False(seal.KeyState.WillNotOpen);
        Assert.False(seal.CanSeal);
        Assert.Null(seal.Unseal(sealedValue, "purpose"));
        Assert.Null(seal.PasswordFor("Certificates"));
        Assert.Null(seal.KeyId);
        Assert.Throws<InvalidOperationException>(() => seal.Seal([4], "purpose"));
        Assert.Throws<InvalidOperationException>(() => seal.SetAside(Path.Combine(_root, "set-aside")));
        Assert.False(Directory.Exists(Path.Combine(_root, "set-aside")));

        keeper.Locked = false;

        Assert.Equal(DataKeyState.Usable, seal.KeyState);
        Assert.Equal([1, 2, 3], seal.Unseal(sealedValue, "purpose"));
    }

    // A key copy is put back over a locked key as over a lost one: the way
    // out for whoever forgot every password. When its key opens all that is
    // kept, the locked file is written over and no copy of it is left; when
    // something kept does not open with it, the locked file is set aside, since
    // it may hold another key. Refused, a forgotten password would leave only
    // starting over; set aside always, the passwords of then would open what is
    // kept after they are changed; never, a second key would be lost for good.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopysKey_TakesThePlaceOfALockedOne_KeptOnlyWhenItMayBeAnother(bool anotherKeysFile)
    {
        var keeper = new LockingKeyKeeper();
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        var seal = new DataSeal(Secrets, keeper, stations);
        StationFile.SealedIn(stations, seal).Write("line1", [1]);
        byte[] key = seal.KeyForCopy();
        string keyFile = Path.Combine(Secrets, "data.key");
        byte[] old = File.ReadAllBytes(keyFile);
        keeper.Locked = true;
        string destination = Path.Combine(_root, "set-aside");
        if (anotherKeysFile)
        {
            File.WriteAllBytes(StationFile.SealedIn(stations, seal).PathOf("line2"), [1, 2, 3]);
        }

        Assert.True(seal.PutBack(key, destination, [StationFile.SealedIn(stations, seal)]));

        Assert.Equal(anotherKeysFile, Directory.Exists(destination));
        if (anotherKeysFile)
        {
            Assert.Equal(old, File.ReadAllBytes(Path.Combine(destination, "data.key")));
        }

        var reopened = new DataSeal(Secrets, new PlainKeyKeeper(), stations);
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(stations, reopened).Open("line1").State);
    }

    // Keeping the key anew rewrites the key's file alone, as the new
    // protection makes it, and everything sealed opens as before; refused,
    // with the file as it was, while the key is locked or lost. Any other
    // file touched, or a key that did not open written over, would lose
    // what was kept.
    [Fact]
    public void KeepingTheKeyAnew_ChangesOnlyItsFile_AndNeedsAKeyThatOpens()
    {
        var keeper = new LockingKeyKeeper();
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        var seal = new DataSeal(Secrets, keeper, stations);
        StationFile.SealedIn(stations, seal).Write("line1", [7]);
        string keyFile = Path.Combine(Secrets, "data.key");
        byte[] station = File.ReadAllBytes(Directory.GetFiles(stations).Single());
        byte[] key = File.ReadAllBytes(keyFile);

        seal.Rekeep(open => [LockingKeyKeeper.Marked, .. open]);

        Assert.Equal([LockingKeyKeeper.Marked, .. key], File.ReadAllBytes(keyFile));
        Assert.Equal(station, File.ReadAllBytes(Directory.GetFiles(stations).Single()));
        Assert.Equal([7], StationFile.SealedIn(stations, seal).Open("line1").Value);

        byte[] rekept = File.ReadAllBytes(keyFile);
        keeper.Locked = true;
        Assert.Throws<InvalidOperationException>(() => seal.Rekeep(open => [9, .. open]));
        Assert.Equal(rekept, File.ReadAllBytes(keyFile));
        keeper.Locked = false;
        File.WriteAllBytes(keyFile, [1, 2, 3]);
        Assert.Throws<InvalidOperationException>(() => seal.Rekeep(open => [9, .. open]));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(keyFile));
    }

    // What runs after the key is kept anew runs once, when its file is
    // already written, so whoever asked can rely on the new way of keeping it
    // having reached the disk: tried by reading the key file from the action.
    // Risk: an action that never runs (a keeper told nothing, still holding
    // the old way) or runs before the file is written (told too early).
    [Fact]
    public void WhatRunsAfterKeepingTheKeyAnew_RunsOnce_WithTheFileAlreadyWritten()
    {
        var keeper = new LockingKeyKeeper();
        var seal = new DataSeal(Secrets, keeper);
        seal.KeyFor("make it");
        string keyFile = Path.Combine(Secrets, "data.key");
        byte[] key = File.ReadAllBytes(keyFile);
        List<byte[]> seen = [];

        seal.Rekeep(open => [LockingKeyKeeper.Marked, .. open], () => seen.Add(File.ReadAllBytes(keyFile)));

        Assert.Equal([[LockingKeyKeeper.Marked, .. key]], seen);
    }

    // A key put back in place of one that will not open is accepted when it
    // opens something kept in any one of the places given, not only when it
    // opens something in each of them: a place with nothing sealed in it (no
    // credential made yet, say) is no reason to refuse the copy that opens
    // the rest. Tried with a place with nothing sealed beside the three that
    // hold something. Risk: a key copy refused for a folder that is empty,
    // at the moment it is needed to recover the installation.
    [Fact]
    public void AKeyThatOpensOneOfSeveralKeptPlaces_IsPutBack()
    {
        (DataSeal seal, string stations, string data) = KeptInThreePlaces();
        byte[] key = seal.KeyForCopy();
        File.WriteAllBytes(Path.Combine(Secrets, "data.key"), [1, 2, 3]);
        SealedFolder[] kept = [.. Kept(seal, stations, data), new SealedFolder(Path.Combine(_root, "empty"), "access", seal)];

        Assert.True(seal.PutBack(key, Path.Combine(_root, "set-aside"), kept));
    }

    // A data key's name is the hash of the key under a prefix of DataRelay's
    // own, written in capitals as hexadecimal, so that it names the key
    // without being a hash of the key alone, which another program might make
    // of the same bytes for its own ends. Tried against SHA-256 of the prefix
    // and the key. Risk: the name of a key changed, which every key copy
    // already made would then not be taken for the key it carries.
    [Fact]
    public void TheNameOfAKey_IsTheHashOfItUnderDataRelaysPrefix()
    {
        byte[] key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(DataKey.SizeInBytes);
        byte[] prefixed = [.. System.Text.Encoding.UTF8.GetBytes("DataRelay data key "), .. key];

        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(prefixed)), DataSeal.IdOf(key));
    }

    // An empty value seals and opens back as empty, not as one that will not
    // open: its sealed content is the nonce and the tag alone. Risk: a value
    // saved empty read back as damaged.
    [Fact]
    public void AnEmptyValue_OpensBackEmpty()
    {
        var seal = new DataSeal(Secrets, new PlainKeyKeeper());

        byte[]? opened = seal.Unseal(seal.Seal([], "empty"), "empty");

        Assert.NotNull(opened);
        Assert.Empty(opened);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Locked while told so, as a keeper waiting for a password is; a file
    // starting with Marked is the key behind that byte.
    private sealed class LockingKeyKeeper : IDataKeyKeeper
    {
        public const byte Marked = 0xAA;

        public bool Locked { get; set; }

        public byte[] Protect(byte[] key) => [.. key];

        public byte[] Unprotect(byte[] protectedKey)
        {
            if (Locked)
            {
                throw new DataKeyLockedException();
            }

            return protectedKey.Length == DataKey.SizeInBytes + 1 && protectedKey[0] == Marked ? protectedKey[1..] : [.. protectedKey];
        }
    }

    // Refused the key whenever asked to open it, as an account without access is.
    private sealed class RefusedKeyKeeper : IDataKeyKeeper
    {
        public byte[] Protect(byte[] key) => key;

        public byte[] Unprotect(byte[] protectedKey) => throw new UnauthorizedAccessException("Refused.");
    }

    // Stores a key of its own, as another process would, whenever asked to protect
    // one, leaving nothing protected.
    private sealed class RivalKeyKeeper(string file) : IDataKeyKeeper
    {
        public byte[] Protect(byte[] key)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[DataKey.SizeInBytes]);
            return key;
        }

        public byte[] Unprotect(byte[] protectedKey) => protectedKey;
    }
}
