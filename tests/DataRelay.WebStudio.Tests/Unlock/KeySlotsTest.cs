using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

public sealed class KeySlotsTest
{
    private static readonly KeySlots Slots = CheapHashing.KeySlots;

    private static readonly Secret MarioPassword = new("Mario's own long password");
    private static readonly Secret LuciaPassword = new("Lucia's own long password");

    // The product's slots are written at the full cost, 600 000 rounds of
    // PBKDF2: a reader at 599 999 cannot open one, one at the full cost can.
    // The other tests run at a lower cost; if that cost leaked into the
    // product, a stolen key file would be that much faster to break.
    [Fact]
    public void TheProductsSlots_AreWrittenAtTheFullCost()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = new KeySlots().Put(null, key, "Mario", MarioPassword);

        Assert.Null(new KeySlots(PasswordFile.AtCost(KeySlots.SlotHeader, PasswordFile.Iterations - 1)).Open(file, "Mario", MarioPassword));
        Assert.Equal(key, new KeySlots(PasswordFile.Full(KeySlots.SlotHeader)).Open(file, "Mario", MarioPassword)?.Key);
    }

    // A slot opens only with its own name, in any case, and its own
    // password: tried with the right pair, the name in capitals, a wrong
    // password, another administrator's right password under this name,
    // a byte of the file changed, and a file that is no slots file. One
    // password opening in another's name would put the wrong person in the
    // audit log as the one who started the plant.
    [Fact]
    public void ASlot_OpensOnlyWithItsNameAndItsPassword()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = Slots.Put(Slots.Put(null, key, "Mario", MarioPassword), key, "Lucia", LuciaPassword);

        KeySlots.Opened? opened = Slots.Open(file, "Mario", MarioPassword);
        Assert.NotNull(opened);
        Assert.Equal(key, opened.Key);
        Assert.Equal("Mario", opened.Name);
        Assert.Equal("Mario", Slots.Open(file, "MARIO", MarioPassword)?.Name);
        Assert.Null(Slots.Open(file, "Mario", new Secret("not the password")));
        Assert.Null(Slots.Open(file, "Mario", LuciaPassword));

        byte[] altered = [.. file];
        altered[^20] ^= 1;
        Assert.Null(Slots.Open(altered, "Lucia", LuciaPassword));
        Assert.Null(Slots.Open(key, "Mario", MarioPassword));
    }

    // Two names the accounts tell apart have a slot each, also when their
    // capitals are the same: tried with a long s in place of an s. Risk: an
    // administrator making an account of such a name, whose password then
    // takes the place of an owner's slot.
    [Fact]
    public void NamesTheAccountsTellApart_NeverShareASlot()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = Slots.Put(null, key, "Rossi", MarioPassword);

        byte[] both = Slots.Put(file, key, "Ro\u017f\u017fi", LuciaPassword);

        Assert.False(KeySlots.Has(file, NamesKey(key), "Ro\u017f\u017fi"));
        Assert.NotNull(Slots.Open(both, "Rossi", MarioPassword));
        Assert.True(KeySlots.Has(file, NamesKey(key), "ROSSI"));
    }

    // A slot opens to its name typed on another keyboard, as signing in does:
    // tried with an accent apart from its letter. Risk: the only administrator
    // at hand refused after a restart, with the right password.
    [Fact]
    public void ANameTypedAnotherWay_OpensItsSlot()
    {
        byte[] file = Slots.Put(null, RandomNumberGenerator.GetBytes(DataSeal.KeySize), "José", MarioPassword);

        Assert.Equal("José", Slots.Open(file, "Jose\x0301", MarioPassword)?.Name);
    }

    // Writing a slot anew replaces that name's slot alone, whatever the
    // case it is written in: the old password stops opening, the new one
    // opens, every other slot opens as before, and a name is found only
    // under the key the slots hold. An old password still opening after a
    // change would let whoever learnt it unlock for ever.
    [Fact]
    public void WritingASlotAnew_ReplacesThatNameAlone()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = Slots.Put(Slots.Put(null, key, "Mario", MarioPassword), key, "Lucia", LuciaPassword);
        var changed = new Secret("Mario's new long password");

        byte[] rewritten = Slots.Put(file, key, "mario", changed);

        Assert.Null(Slots.Open(rewritten, "Mario", MarioPassword));
        Assert.NotNull(Slots.Open(rewritten, "Mario", changed));
        Assert.NotNull(Slots.Open(rewritten, "Lucia", LuciaPassword));
        Assert.True(KeySlots.Has(rewritten, NamesKey(key), "LUCIA"));
        Assert.False(KeySlots.Has(rewritten, NamesKey(key), "Nobody"));
        Assert.False(KeySlots.Has(rewritten, NamesKey(RandomNumberGenerator.GetBytes(DataSeal.KeySize)), "Lucia"));
    }

    // Kept for some names alone, the file holds their slots, as they were,
    // and no other; when none of them has one it stays as it was. Risk: a
    // slot left to somebody no longer an administrator, or a file with no
    // slot left, which nobody could ever unlock.
    [Fact]
    public void KeptForSomeNames_TheFileHoldsTheirSlotsAlone_AndNeverNone()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = Slots.Put(Slots.Put(null, key, "Mario", MarioPassword), key, "Lucia", LuciaPassword);

        byte[] kept = KeySlots.Only(file, NamesKey(key), ["LUCIA", "Nobody"]);

        Assert.Equal(1, KeySlots.Count(kept));
        Assert.NotNull(Slots.Open(kept, "Lucia", LuciaPassword));
        Assert.Equal(file, KeySlots.Only(file, NamesKey(key), ["Nobody"]));
        Assert.Equal(file, KeySlots.Only(file, NamesKey(key), []));
    }

    // The file names no administrator, as typed or in capitals, and says
    // what it is in its header. The key's file is read by whoever can read
    // the data folder, and the names of the people who can stop a plant are
    // worth something to an attacker.
    [Fact]
    public void TheFile_NamesNobody()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        string file = Encoding.UTF8.GetString(Slots.Put(null, key, "Mario", MarioPassword));

        Assert.StartsWith(KeySlots.Header, file, StringComparison.Ordinal);
        Assert.DoesNotContain("Mario", file, StringComparison.OrdinalIgnoreCase);
    }

    // Taking a slot away removes that name's alone, in any case: its
    // password stops opening, the other's still opens, a name with no slot
    // leaves the file as it was, and the last slot is refused with
    // LastSlotException. A file of no slots would open for nobody and keep
    // the next start locked for good.
    [Fact]
    public void TakingASlotAway_RemovesThatNameAlone_AndNeverTheLast()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = Slots.Put(Slots.Put(null, key, "Mario", MarioPassword), key, "Lucia", LuciaPassword);

        byte[] without = KeySlots.Without(file, NamesKey(key), "MARIO");

        Assert.Null(Slots.Open(without, "Mario", MarioPassword));
        Assert.NotNull(Slots.Open(without, "Lucia", LuciaPassword));
        Assert.Equal(1, KeySlots.Count(without));
        Assert.Same(without, KeySlots.Without(without, NamesKey(key), "Nobody"));
        Assert.Throws<LastSlotException>(() => KeySlots.Without(without, NamesKey(key), "Lucia"));
    }

    // A file that carries the header and holds JSON of no slots list at all
    // (null, or an object without one) is as damaged as a cut one: no slot
    // opens, none is written into it or taken out of it, and both throw
    // IOException. One that holds an empty list is whole and takes a slot, the
    // first, which is how it differs. Taking a missing list for an empty one
    // would let a slot written into it drop whatever the file's mender meant to
    // keep, and a file written with none would have no way to be told from
    // a damaged one.
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    public void AFileWithNoSlotsList_IsDamaged_AnEmptyListIsNot(string json)
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] none = [.. Encoding.ASCII.GetBytes(KeySlots.Header), .. Encoding.UTF8.GetBytes(json)];
        byte[] empty = [.. Encoding.ASCII.GetBytes(KeySlots.Header), .. """{"Slots":[]}"""u8.ToArray()];

        Assert.Equal(0, KeySlots.Count(none));
        Assert.Null(Slots.Open(none, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => Slots.Put(none, key, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => KeySlots.Without(none, NamesKey(key), "Mario"));
        Assert.Equal(1, KeySlots.Count(Slots.Put(empty, key, "Mario", MarioPassword)));
    }

    // A slots list with a null in it, or a slot without its tag or its sealed
    // content, makes the file as damaged as a cut one: no slot opens, none
    // is written in or taken out, both throwing IOException. Read as slots,
    // the missing value would throw where the unlock page or the key
    // passwords' switch asks, instead of saying the file is damaged.
    [Theory]
    [InlineData("""{"Slots":[null]}""")]
    [InlineData("""{"Slots":[{"Tag":"00"}]}""")]
    [InlineData("""{"Slots":[{"Sealed":"AA=="}]}""")]
    public void ASlotsListWithAHole_IsDamaged(string json)
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] file = [.. Encoding.ASCII.GetBytes(KeySlots.Header), .. Encoding.UTF8.GetBytes(json)];

        Assert.Equal(0, KeySlots.Count(file));
        Assert.Null(Slots.Open(file, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => Slots.Put(file, key, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => KeySlots.Without(file, NamesKey(key), "Mario"));
    }

    // A slots file written with no file to start from holds the one slot
    // asked for, and nothing else: a first slot written into a missing file is
    // no more than that slot. Reading a file that was not there would throw
    // where the first administrator's slot is to be made.
    [Fact]
    public void PuttingASlot_WithNoFile_MakesAFileOfThatSlot()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);

        byte[] file = Slots.Put(null, key, "Mario", MarioPassword);

        Assert.Equal(1, KeySlots.Count(file));
        Assert.Equal(key, Slots.Open(file, "Mario", MarioPassword)?.Key);
    }

    // A slots file whose text after the header is damaged, or a file that
    // is no slots file, holds no slot that opens, and no slot is written
    // into it or taken out of it: both throw IOException and nothing new is
    // made of it. Written anew, it would keep the one slot being changed and
    // drop every other administrator's, which a person could still mend
    // from the damaged file.
    [Fact]
    public void ADamagedFile_OpensForNobody_AndIsNeverWrittenOver()
    {
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] whole = Slots.Put(Slots.Put(null, key, "Mario", MarioPassword), key, "Lucia", LuciaPassword);
        byte[] cut = whole[..^10];
        byte[] other = "not a slots file"u8.ToArray();

        Assert.True(KeySlots.Carries(cut));
        Assert.Equal(0, KeySlots.Count(cut));
        Assert.Null(Slots.Open(cut, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => Slots.Put(cut, key, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => Slots.Put(other, key, "Mario", MarioPassword));
        Assert.Throws<IOException>(() => KeySlots.Without(cut, NamesKey(key), "Lucia"));
    }

    private static byte[] NamesKey(byte[] key) => DataSeal.KeyWith(key, KeySlots.NamesUse);
}
