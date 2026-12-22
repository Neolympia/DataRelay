using System.Globalization;
using System.Numerics;
using CsCheck;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs.Reading;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Reading;

// A literal written in a station file becomes the value a tag is compared
// with or written. Each integer type takes exactly its own range, and a
// number is the number written; checked over the whole range rather than on
// a few examples.
public sealed class PlcLiteralTests
{
    // For each integer type a literal is accepted exactly when it lies within
    // the type's range, and then it is the number written; one past either
    // end is refused. A range wrong by one would let a station carry a value
    // the PLC cannot hold, or reject one it can.
    [Theory]
    [MemberData(nameof(PlcIntegers.Types), MemberType = typeof(PlcIntegers))]
    public void AnIntegerInsideTheTypesRange_IsThatNumber_AndOneOutsideIsRefused(PlcType type)
    {
        (_, BigInteger low, BigInteger high, _) = PlcIntegers.Of(type);
        BigInteger span = high - low;
        Gen<BigInteger> inside = Gen.Frequency(
            (1, Gen.OneOf(PlcIntegers.Edges.Where(number => number >= low && number <= high).ToArray())),
            (1, Gen.ULong.Select(offset => low + (new BigInteger(offset) % (span + 1)))));
        Gen<BigInteger> outside = Gen.Frequency(
            (1, Gen.OneOf(PlcIntegers.Edges.Where(number => number < low || number > high).ToArray())),
            (1, Gen.Select(Gen.Bool, Gen.ULong).Select((below, distance) => below ? low - 1 - distance : high + 1 + distance)));

        Gen.Select(inside, outside).Sample((number, beyond) =>
        {
            object? value = PlcLiteral.Of(type, number.ToString(CultureInfo.InvariantCulture));
            Assert.NotNull(value);
            Assert.Equal(number, BigInteger.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture));
            Assert.Null(PlcLiteral.Of(type, beyond.ToString(CultureInfo.InvariantCulture)));
        }, iter: 300);

        // The extremes themselves, whatever the generator drew.
        Assert.NotNull(PlcLiteral.Of(type, low.ToString(CultureInfo.InvariantCulture)));
        Assert.NotNull(PlcLiteral.Of(type, high.ToString(CultureInfo.InvariantCulture)));
    }

    public static TheoryData<PlcType, string> Slips => new()
    {
        { TestTypes.Ratio, "1e39" }, { TestTypes.Ratio, "-1e39" }, { TestTypes.Ratio, "NaN" }, { TestTypes.Ratio, "Infinity" },
        { TestTypes.Measure, "1e999" }, { TestTypes.Measure, "-1e999" }, { TestTypes.Measure, "NaN" }, { TestTypes.Measure, "-Infinity" },
    };

    // A literal of a real type is taken only when it is a finite number. What
    // is beyond the type's range reads as infinity, and "NaN" or "Infinity"
    // read as themselves: a tag set or compared to either is almost always a
    // slip of the keyboard, and a packet could not even carry it.
    [Theory]
    [MemberData(nameof(Slips))]
    public void ARealLiteralThatIsNotFinite_IsRefused(PlcType type, string slip)
    {
        Assert.Null(PlcLiteral.Of(type, slip));
    }

    // Any finite number reads back as itself, to the last bit.
    [Fact]
    public void AFiniteRealLiteral_IsTheNumberWritten()
    {
        Gen.Float.Where(float.IsFinite).Sample(number =>
        {
            object? value = PlcLiteral.Of(TestTypes.Ratio, number.ToString("R", CultureInfo.InvariantCulture));
            Assert.NotNull(value);
            Assert.Equal(number, value);
        }, iter: 300);
        Gen.Double.Where(double.IsFinite).Sample(number =>
        {
            object? value = PlcLiteral.Of(TestTypes.Measure, number.ToString("R", CultureInfo.InvariantCulture));
            Assert.NotNull(value);
            Assert.Equal(number, value);
        }, iter: 300);
    }

    private static readonly PlcType[] WithLiteral =
    [
        TestTypes.Flag,
        TestTypes.Tiny, TestTypes.Octet, TestTypes.Level, TestTypes.Small, TestTypes.Half,
        TestTypes.Count, TestTypes.Tally, TestTypes.Large, TestTypes.Huge,
        TestTypes.Ratio, TestTypes.Measure,
        TestTypes.Letter, TestTypes.Glyph, TestTypes.Note, TestTypes.Prose,
    ];

    // A literal is supported exactly for the listed types: never for a
    // temporal type, whose text format is not settled. The test controller
    // has a type of every form, each checked against a list written here, so
    // a new form fails this test until somebody decides whether a person may
    // type it; a temporal type let through would put a guessed value into a
    // station.
    [Fact]
    public void ALiteral_IsSupportedExactlyForTheTypesAPersonCanType()
    {
        foreach (PlcType type in TestTypes.Instance.All)
        {
            Assert.True(WithLiteral.Contains(type) == PlcLiteral.Supported(type), $"{type}");
        }
    }

    // A character literal is taken only when it is exactly one UTF-16
    // unit, and it is that character; an empty text, two characters or a
    // surrogate pair are refused rather than cut to their first unit, which
    // would write to the PLC a character nobody typed.
    [Theory]
    [InlineData("Letter")]
    [InlineData("Glyph")]
    public void ACharacterLiteral_IsOneUnit_AndAnythingElseIsRefused(string typeName)
    {
        PlcType type = TestTypes.Named(typeName)!;

        Gen<char> typed = type == TestTypes.Letter ? Gen.Char[' ', '~'] : Gen.Char;
        typed.Sample(character =>
        {
            object? value = PlcLiteral.Of(type, character.ToString());
            Assert.NotNull(value);
            Assert.Equal(character, value);
        }, iter: 300);

        Assert.Null(PlcLiteral.Of(type, ""));
        Assert.Null(PlcLiteral.Of(type, "AB"));
        Assert.Null(PlcLiteral.Of(type, "😀"));
    }

    // A literal is a value its type admits, up to the type's last character:
    // 'é' is no Letter nor in a Note, which hold ASCII, while a Glyph and a
    // Prose take '€'. Risk: a station that validates a character the PLC's tag
    // cannot hold, which then stops every run that writes it.
    [Fact]
    public void ALiteralTheTypeDoesNotAdmit_IsRefused()
    {
        Assert.Equal('e', PlcLiteral.Of(TestTypes.Letter, "e"));
        Assert.Null(PlcLiteral.Of(TestTypes.Letter, "é"));
        Assert.Null(PlcLiteral.Of(TestTypes.Note, "5 é"));
        Assert.Equal('€', PlcLiteral.Of(TestTypes.Glyph, "€"));
        Assert.Equal("5 €", PlcLiteral.Of(TestTypes.Prose, "5 €"));
    }
}
