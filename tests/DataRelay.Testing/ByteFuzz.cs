using CsCheck;

namespace DataRelay.Testing;

// Bytes as a fuzzer makes them from what came off a real device or out of
// DataRelay itself: a seed with a few edits at once (a byte set, a bit
// flipped, bytes inserted, removed or repeated, the end cut off), and now and
// then bytes of no seed at all. Edits on a real seed reach past the first
// checks a reader makes, where random bytes alone would stop.
public static class ByteFuzz
{
    // The values that sit on a reader's borders: zero, one, the sign bit, the
    // long forms of a BER length, all ones.
    private static readonly byte[] Telling = [0x00, 0x01, 0x7F, 0x80, 0x81, 0x82, 0x83, 0x84, 0xFF];

    private static readonly Gen<(int Kind, uint At, int Span, byte Value)> Edit = Gen.Select(
        Gen.Int[0, 5],
        Gen.UInt,
        Gen.Int[1, 16],
        Gen.Frequency((1, Gen.Byte), (1, Gen.Int[0, Telling.Length - 1].Select(at => Telling[at]))));

    public static Gen<byte[]> Edited(params byte[][] seeds) => Gen.Frequency(
        (1, Gen.Byte.Array[0, 64]),
        (9, Gen.Select(Gen.Int[0, seeds.Length - 1], Edit.Array[1, 6], (seed, edits) => Apply(seeds[seed], edits))));

    private static byte[] Apply(byte[] seed, (int Kind, uint At, int Span, byte Value)[] edits)
    {
        List<byte> bytes = [.. seed];
        foreach ((int kind, uint at, int span, byte value) in edits)
        {
            int place = (int)(at % (uint)(bytes.Count + 1));
            int length = Math.Min(span, bytes.Count - place);
            switch (kind)
            {
                case 0 when place < bytes.Count:
                    bytes[place] = value;
                    break;
                case 1 when place < bytes.Count:
                    bytes[place] ^= (byte)(1 << (value % 8));
                    break;
                case 2:
                    bytes.InsertRange(place, Enumerable.Repeat(value, span));
                    break;
                case 3:
                    bytes.RemoveRange(place, length);
                    break;
                case 4:
                    bytes.InsertRange(place, bytes.GetRange(place, length));
                    break;
                case 5:
                    bytes.RemoveRange(place, bytes.Count - place);
                    break;
            }
        }

        return [.. bytes];
    }
}
