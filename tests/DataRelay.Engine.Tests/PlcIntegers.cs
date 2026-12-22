using System.Numerics;
using CsCheck;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.Tests;

// The range of every PLC integer type, as BigInteger so that a model never
// overflows, and numbers drawn so that the edges of every range come up
// often: a generator spread evenly over 2^64 almost never lands on the
// values where an off-by-one hides.
internal static class PlcIntegers
{
    public static readonly (PlcType Type, BigInteger Min, BigInteger Max, Type Clr)[] Ranges =
    [
        (TestTypes.Tiny, sbyte.MinValue, sbyte.MaxValue, typeof(sbyte)),
        (TestTypes.Level, byte.MinValue, byte.MaxValue, typeof(byte)),
        (TestTypes.Octet, byte.MinValue, byte.MaxValue, typeof(byte)),
        (TestTypes.Small, short.MinValue, short.MaxValue, typeof(short)),
        (TestTypes.Half, ushort.MinValue, ushort.MaxValue, typeof(ushort)),
        (TestTypes.Count, int.MinValue, int.MaxValue, typeof(int)),
        (TestTypes.Tally, uint.MinValue, uint.MaxValue, typeof(uint)),
        (TestTypes.Large, long.MinValue, long.MaxValue, typeof(long)),
        (TestTypes.Huge, ulong.MinValue, ulong.MaxValue, typeof(ulong)),
    ];

    public static TheoryData<PlcType> Types => new(Ranges.Select(range => range.Type));

    public static (PlcType Type, BigInteger Min, BigInteger Max, Type Clr) Of(PlcType type) =>
        Ranges.Single(range => range.Type == type);

    // Each end of every range, one inside and one outside it; zero and its
    // neighbours are among them.
    public static IReadOnlyList<BigInteger> Edges { get; } = Ranges
        .SelectMany(range => (BigInteger[])[range.Min - 1, range.Min, range.Min + 1, range.Max - 1, range.Max, range.Max + 1])
        .Distinct()
        .ToArray();

    public static Gen<BigInteger> Near { get; } = Gen.Frequency(
        (3, Gen.Int[0, Edges.Count - 1].Select(index => Edges[index])),
        (1, Gen.Int[-1000, 1000].Select(number => new BigInteger(number))),
        (1, Gen.Long.Select(number => new BigInteger(number))),
        (1, Gen.ULong.Select(number => new BigInteger(number))));
}
