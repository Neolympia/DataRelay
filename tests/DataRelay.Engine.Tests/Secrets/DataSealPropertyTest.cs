using CsCheck;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

// What every kept file rests on, over any value and any purpose: a station, a
// credential, an account file and each line of the audit log are sealed so.
[Collection(PropertyTests.Name)]
public sealed class DataSealPropertyTest : IDisposable
{
    // A purpose as DataRelay names one: not white space alone, which sealing
    // refuses.
    private static readonly Gen<string> Purpose = TextFuzz.Any.Where(text => !string.IsNullOrWhiteSpace(text));

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-seal-property-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Any value sealed for any purpose opens back byte for byte for that
    // purpose and for no other, and sealed twice gives two different
    // contents. Risk: a value altered on the way, read back as a refused
    // login or a station other than the one saved; a file made to read as
    // another, a credential's under another name or a line moved to another
    // month; a nonce repeated, which breaks AES-GCM.
    [Fact]
    public void AnyValue_OpensBackForItsPurposeAlone()
    {
        var seal = new DataSeal(Path.Combine(_root, "secrets"), new PlainKeyKeeper());

        Gen.Select(Gen.Byte.Array[0, 300], Purpose, Purpose).Sample((value, purpose, other) =>
        {
            byte[] content = seal.Seal(value, purpose);

            Assert.Equal(value, seal.Unseal(content, purpose));
            Assert.NotEqual(content, seal.Seal(value, purpose));
            if (!string.Equals(purpose, other, StringComparison.Ordinal))
            {
                Assert.Null(seal.Unseal(content, other));
            }
        }, iter: 2000);
    }

    // A sealed content with any one bit changed, cut short anywhere or with
    // bytes added at its end does not open: it gives null, never another
    // value and never an exception. Risk: a file altered on the disk read
    // as a value nobody saved, or a damaged file stopping the start.
    [Fact]
    public void AnyChange_ToASealedContent_KeepsItShut()
    {
        var seal = new DataSeal(Path.Combine(_root, "secrets"), new PlainKeyKeeper());

        Gen.Select(Gen.Byte.Array[0, 300], Purpose, Gen.Int[0, int.MaxValue], Gen.Int[0, 2], Gen.Byte.Array[1, 8]).Sample((value, purpose, at, kind, more) =>
        {
            byte[] content = seal.Seal(value, purpose);
            byte[] changed = kind switch
            {
                0 => Flipped(content, at),
                1 => content[..(at % content.Length)],
                _ => [.. content, .. more],
            };

            Assert.Null(seal.Unseal(changed, purpose));
        }, iter: 2000);
    }

    private static byte[] Flipped(byte[] content, int at)
    {
        byte[] copy = [.. content];
        copy[at / 8 % copy.Length] ^= (byte)(1 << (at % 8));
        return copy;
    }
}
