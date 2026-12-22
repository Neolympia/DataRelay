using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.KeyCopy;

public sealed class KeyCopyFileTest
{
    private static readonly Secret Password = new("Forno linea 3: pressa ferma!");

    private static KeyCopyFile Copy => new(CheapHashing.ForKeyCopy);

    // A key copy holds a data key and nothing else, so a content that is not
    // exactly 32 bytes is refused when writing, one byte short and one byte
    // over included. A copy of anything else would pass for the other half of a
    // full restore and fail only when the data is lost.
    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void AKeyThatIsNot32Bytes_IsNotWritten(int length)
    {
        Assert.Throws<ArgumentException>(() => Copy.Write(new byte[length], Password));
    }

    // A file whose content is not exactly 32 bytes is refused as damaged when
    // read, even though its tag passes under the right password, one byte short
    // and one byte over included: a key of another length would be taken for
    // the data key and open nothing.
    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void AFileHoldingAnotherLengthThan32Bytes_IsRefusedAsDamaged(int length)
    {
        byte[] file = CheapHashing.ForKeyCopy.Write(new byte[length], Password);

        PasswordFileException refused = Assert.Throws<PasswordFileException>(() => Copy.Read(file, Password));

        Assert.Equal(PasswordFileRefusal.Damaged, refused.Refusal);
    }

    // A key of 32 bytes, the one length a copy holds, is written and read
    // back as it was under its own password. Risk: a bound that refuses the
    // right length, so that no key copy could be made or read.
    [Fact]
    public void A32ByteKey_IsWrittenAndReadBack()
    {
        byte[] key = new byte[DataSeal.KeySize];
        key.AsSpan().Fill(7);

        Assert.Equal(key, Copy.Read(Copy.Write(key, Password), Password));
    }
}
