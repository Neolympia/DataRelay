using CsCheck;

namespace DataRelay.Testing;

// Values as a server or a database may hand them over, of whatever CLR type
// and at its edges: every number type at its limits and in between, the real
// numbers that are no number, characters and texts that are half a pair or
// very long, moments at the ends of their range, a time span either way,
// bytes, nothing at all, and arrays of these, typed, mixed, nested or of two
// dimensions.
public static class ValueFuzz
{
    private static readonly object?[] Odd = [null, DBNull.Value, new object(), Guid.Empty];

    private static readonly Gen<object?> Scalar = Gen.OneOf(
        Gen.Int[0, Odd.Length - 1].Select(at => Odd[at]),
        Gen.Bool.Select(value => (object?)value),
        Edged(Gen.SByte, sbyte.MinValue, sbyte.MaxValue, (sbyte)0, (sbyte)1, (sbyte)-1),
        Edged(Gen.Byte, byte.MinValue, byte.MaxValue, (byte)1, (byte)127, (byte)128),
        Edged(Gen.Short, short.MinValue, short.MaxValue, (short)0, (short)1, (short)-1),
        Edged(Gen.UShort, ushort.MinValue, ushort.MaxValue, (ushort)1, (ushort)0xD800),
        Edged(Gen.Int, int.MinValue, int.MaxValue, 0, 1, -1, 86_399_999, 86_400_000),
        Edged(Gen.UInt, uint.MinValue, uint.MaxValue, 1u, 86_399_999u, 86_400_000u),
        Edged(Gen.Long, long.MinValue, long.MaxValue, 0L, 1L, -1L, 1L << 53, (1L << 53) + 1),
        Edged(Gen.ULong, ulong.MinValue, ulong.MaxValue, 1ul, ulong.MaxValue - 1),
        Edged(Gen.Float, float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.MinValue, float.Epsilon, -0f, 0.5f, 16_777_217f),
        Edged(Gen.Double, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, double.Epsilon, -0d, 0.1d, 1e300),
        Edged(Gen.Decimal, decimal.MaxValue, decimal.MinValue, 0m, 0.5m, -0.5m, decimal.MaxValue / 3),
        Edged(Gen.Char, '\0', '\x7F', '\xFF', '\u0100', '\uD800', '\uDC00', '\uFFFF'),
        Edged(Gen.String, "", " ", "\uD800", "\uDC00x", "é漢😀", new string('x', 5000), "2026-04-03", "12:00:00", "-1"),
        Edged(Gen.DateTime, DateTime.MinValue, DateTime.MaxValue, new DateTime(1990, 1, 1), new DateTime(2089, 12, 31, 23, 59, 59, 999), DateTime.UnixEpoch),
        Edged(Gen.DateTimeOffset, DateTimeOffset.MinValue, DateTimeOffset.MaxValue),
        Edged(Gen.TimeSpan, TimeSpan.MinValue, TimeSpan.MaxValue, TimeSpan.Zero, TimeSpan.FromDays(1), TimeSpan.FromTicks(-1)),
        Gen.Byte.Array[0, 16].Select(bytes => (object?)bytes));

    // A scalar, or an array of them: of one CLR type, as a server gives one,
    // or of any, or of arrays, or of two dimensions; with the values of a
    // piece's own domain beside the common ones.
    public static Gen<object?> Any(params Gen<object?>[] own)
    {
        Gen<object?> scalar = own.Length == 0 ? Scalar : Gen.OneOf([Scalar, .. own]);
        Gen<object?> typed = Gen.Select(scalar, Gen.Int[0, 4], (first, length) => (object?)Typed(first, length));
        return Gen.Frequency(
            (6, scalar),
            (2, typed),
            (1, scalar.Array[0, 4].Select(items => (object?)items)),
            (1, typed.Array[0, 3].Select(items => (object?)items)),
            (1, Gen.Int[0, 3].Select(rows => (object?)new int[rows, 2])));
    }

    // An array of the first value's type, of copies of it: a server sends an
    // array of one type, and the copies keep the value at its edge.
    private static Array Typed(object? first, int length)
    {
        Array array = Array.CreateInstance(first?.GetType() ?? typeof(object), length);
        for (int i = 0; i < length; i++)
        {
            array.SetValue(first, i);
        }

        return array;
    }

    private static Gen<object?> Edged<T>(Gen<T> any, params T[] edges) =>
        Gen.Frequency((1, any), (1, Gen.Int[0, edges.Length - 1].Select(at => edges[at]))).Select(value => (object?)value);
}
