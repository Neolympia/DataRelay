using System.Security.Cryptography;
using System.Text;
using CsCheck;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

// The slots file sits in the data folder, where a broken disk, a person
// mending it by hand or someone with no password at all can leave anything.
[Collection(PropertyTests.Name)]
public sealed class KeySlotsFuzzTest
{
    private static readonly KeySlots Slots = CheapHashing.KeySlots;

    private static readonly Secret Password = new("Mario's own long password");

    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);

    private static readonly byte[] Whole = Slots.Put(Slots.Put(null, Key, "Mario", Password), Key, "Lucia", Password);

    // Whatever the file holds after its header, JSON edited from a real
    // file or its bytes edited, a slot opens only as the key it was written
    // with, in the name it was written for; counting and finding slots never
    // throw; writing a slot in or taking one out either gives a file or
    // refuses with IOException (damaged) or LastSlotException. Any other
    // exception would stop the unlock page, or the turning on and off of key
    // passwords, on a damaged file instead of saying it is damaged.
    [Fact]
    public void AnySlotsFile_OpensOnlyAsWritten_AndIsChangedOrRefusedAsDamaged()
    {
        string json = Encoding.UTF8.GetString(Whole.AsSpan(KeySlots.Header.Length));
        byte[] namesKey = DataSeal.KeyWith(Key, KeySlots.NamesUse);
        Gen<byte[]> files = Gen.OneOf(
            JsonFuzz.Edited([json]).Select(text => (byte[])[.. Encoding.ASCII.GetBytes(KeySlots.Header), .. Encoding.UTF8.GetBytes(text)]),
            ByteFuzz.Edited(Whole));

        files.Sample(file =>
        {
            KeySlots.Count(file);
            KeySlots.Has(file, namesKey, "Mario");
            if (Slots.Open(file, "Mario", Password) is { } opened)
            {
                Assert.Equal(Key, opened.Key);
                Assert.Equal("Mario", opened.Name);
            }

            Assert.True(Record.Exception(() => Slots.Put(file, Key, "Mario", Password)) is null or IOException);
            Assert.True(Record.Exception(() => KeySlots.Without(file, namesKey, "Mario")) is null or IOException or LastSlotException);
        }, iter: 500);
    }
}
