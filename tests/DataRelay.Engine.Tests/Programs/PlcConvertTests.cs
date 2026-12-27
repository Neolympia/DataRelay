using System.Globalization;
using System.Numerics;
using CsCheck;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using Xunit;

namespace DataRelay.Engine.Tests.Programs;

// Every value that moves between blocks goes through here; nothing is ever
// cut short or rounded on the way.
[Collection(PropertyTests.Name)]
public sealed class PlcConvertTests
{
    public static TheoryData<object, PlcType, int?, object> Fitting => new()
    {
        { 42, TestTypes.Small, null, (short)42 },
        { 50L, TestTypes.Count, null, 50 },
        { 3.0, TestTypes.Level, null, (byte)3 },
        { true, TestTypes.Count, null, 1 },
        { false, TestTypes.Count, null, 0 },
        { true, TestTypes.Ratio, null, 1f },
        { false, TestTypes.Ratio, null, 0f },
        { true, TestTypes.Measure, null, 1.0 },
        { false, TestTypes.Measure, null, 0.0 },
        { 1, TestTypes.Flag, null, true },
        { -0.0, TestTypes.Flag, null, false },
        { 1.0m, TestTypes.Flag, null, true },
        { 7, TestTypes.Measure, null, 7.0 },
        { "ok", TestTypes.Note, 5, "ok" },
        { TimeSpan.FromHours(10.5), TestTypes.Clock, null, 37800000u },
        { new DateTime(2026, 9, 25, 10, 0, 0), TestTypes.Day, null, new DateTime(2026, 9, 25) },
        { "€", TestTypes.Glyph, null, '€' },
        { new DateTime(1980, 1, 1), TestTypes.Stamp, null, new DateTime(1980, 1, 1) },
    };

    // A value from a block that can be represented in the tag's type (a
    // whole-valued number, a bit as 0 or 1, text within the length, a time
    // within the day) arrives in the tag's own CLR type with the same
    // meaning; a value left in another type would fail the write or reach the
    // PLC changed.
    [Theory]
    [MemberData(nameof(Fitting))]
    public void AValueThatFits_ArrivesInTheTagsOwnType(object value, PlcType type, int? maxLength, object expected)
    {
        Assert.Equal(expected, PlcConvert.ToPlc(value, type, maxLength, "x"));
    }

    // A text shown in a message is cut to 80 characters, with three dots, and
    // never inside a character of two UTF-16 units; one of 80 stays whole.
    // Cut inside one, the message would reach the PLC and the log with half a
    // character in it; uncut, a long packet would fill both.
    [Fact]
    public void ATextInAMessage_IsCutAtEighty_NeverInsideACharacter()
    {
        Assert.Equal(new string('a', 80), ForeignText.Abridged(new string('a', 80)));
        Assert.Equal(new string('a', 80) + "...", ForeignText.Abridged(new string('a', 81)));
        Assert.Equal(new string('a', 79) + "...", ForeignText.Abridged(new string('a', 79) + "😀b"));
    }

    // The message of a text its tag cannot hold names the first character
    // refused and what cannot hold it. It is all the PLC's programmer has to
    // find the fault with. Tried with the last character the tag holds
    // before the first it refuses.
    [Fact]
    public void ARefusedText_IsNamedByItsFirstCharacterRefused()
    {
        TransactionException error = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc("5 \x7F € £", TestTypes.Note, 10, "x"));

        Assert.Contains("'€' (U+20AC)", error.Error.Detail, StringComparison.Ordinal);
        Assert.Contains("which a Note cannot hold", error.Error.Detail, StringComparison.Ordinal);
    }

    // A number a message shows is written the same whatever the culture of
    // the computer, with a point. Risk: the PLC's display and the log of an
    // Italian computer saying "12,5", which an integrator elsewhere, or a
    // search through the logs, reads as something else.
    [Fact]
    public void ANumberInAMessage_IsWrittenTheSameInEveryCulture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");

            TransactionException error = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(12.5, TestTypes.Count, null, "x"));

            Assert.Contains("holds 12.5 (Double)", error.Error.Detail, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    public static TheoryData<object?, PlcType, int?> NotFitting => new()
    {
        { 70000, TestTypes.Small, null },
        { 1.5, TestTypes.Count, null },
        { 1.5f, TestTypes.Count, null },
        { float.PositiveInfinity, TestTypes.Count, null },
        { float.NaN, TestTypes.Count, null },
        { double.PositiveInfinity, TestTypes.Count, null },
        { -1, TestTypes.Tally, null },
        { 2, TestTypes.Flag, null },
        { "troppo lungo", TestTypes.Note, 5 },
        { null, TestTypes.Count, null },
        { DBNull.Value, TestTypes.Count, null },
        { "12", TestTypes.Count, null },
        { TimeSpan.FromHours(25), TestTypes.Clock, null },
        { TimeSpan.FromHours(-1), TestTypes.Clock, null },
        { 86_400_000u, TestTypes.Clock, null },
        { 1e300, TestTypes.Clock, null },
        { 1e300, TestTypes.Span, null },
        { TimeSpan.FromSeconds(2), TestTypes.Span, null },
        { new DateTimeOffset(2026, 9, 25, 10, 0, 0, TimeSpan.Zero), TestTypes.Stamp, null },
        { double.NaN, TestTypes.Measure, null },
        { double.PositiveInfinity, TestTypes.Measure, null },
        { double.NegativeInfinity, TestTypes.Measure, null },
        { float.NaN, TestTypes.Measure, null },
        { float.PositiveInfinity, TestTypes.Measure, null },
        { float.NegativeInfinity, TestTypes.Measure, null },
        { double.NaN, TestTypes.Ratio, null },
        { double.PositiveInfinity, TestTypes.Ratio, null },
        { double.NegativeInfinity, TestTypes.Ratio, null },
        { float.NaN, TestTypes.Ratio, null },
        { float.PositiveInfinity, TestTypes.Ratio, null },
        { float.NegativeInfinity, TestTypes.Ratio, null },
        { '€', TestTypes.Letter, null },
        { "5 €", TestTypes.Note, 10 },
        { new DateTime(1999, 12, 31), TestTypes.Day, null },
        { new DateTime(2080, 1, 1), TestTypes.Stamp, null },
        { new DateTime(1979, 12, 31, 23, 59, 59), TestTypes.Stamp, null },
    };

    // A value that does not fit its tag - too long, out of range, of another
    // kind, not a finite number for a real type, a character or a date
    // the type does not admit - is refused whole, never truncated or wrapped
    // into something the PLC would take for real.
    [Theory]
    [MemberData(nameof(NotFitting))]
    public void AValueThatDoesNotFit_IsNeverCutShort(object? value, PlcType type, int? maxLength)
    {
        TransactionException error = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(value, type, maxLength, "x"));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // A number in each CLR type a block or a procedure can hand over, when
    // that type holds it; with a half added, for the types that can hold one.
    private static readonly Gen<object> Numbers = Gen.Select(PlcIntegers.Near, Gen.Int[0, 13]).Select(As).Where(value => value is not null)!;

    private static object? As(BigInteger number, int kind)
    {
        bool small = BigInteger.Abs(number) < (BigInteger.One << 52);
        return kind switch
        {
            0 when number >= sbyte.MinValue && number <= sbyte.MaxValue => (sbyte)number,
            1 when number >= byte.MinValue && number <= byte.MaxValue => (byte)number,
            2 when number >= short.MinValue && number <= short.MaxValue => (short)number,
            3 when number >= ushort.MinValue && number <= ushort.MaxValue => (ushort)number,
            4 when number >= int.MinValue && number <= int.MaxValue => (int)number,
            5 when number >= uint.MinValue && number <= uint.MaxValue => (uint)number,
            6 when number >= long.MinValue && number <= long.MaxValue => (long)number,
            7 when number >= ulong.MinValue && number <= ulong.MaxValue => (ulong)number,
            8 => (decimal)number,
            9 => (float)number,
            10 => (double)number,
            11 when number == 0 || number == 1 => number == 1,
            12 when small => (double)number + 0.5,
            13 => (decimal)number + 0.5m,
            _ => null
        };
    }

    // The value a number stands for, exactly, when it is whole; a bit is 0 or
    // 1. Read from the number's bits rather than with the conversions the
    // code under test uses, so that the model does not share its mistakes.
    private static BigInteger? Exactly(object value) => value switch
    {
        bool flag => flag ? 1 : 0,
        float single => Binary(single),
        double real => Binary(real),
        decimal number => Scaled(number),
        _ => BigInteger.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture)
    };

    // A double is a 53-bit mantissa times a power of two; it is whole when
    // no bit of the mantissa lies below the point. A float widens to a double
    // exactly.
    private static BigInteger? Binary(double real)
    {
        long bits = BitConverter.DoubleToInt64Bits(real);
        int exponent = (int)((bits >> 52) & 0x7FF);
        if (exponent == 0x7FF)
        {
            return null;
        }

        BigInteger mantissa = exponent == 0 ? bits & 0xF_FFFF_FFFF_FFFF : (bits & 0xF_FFFF_FFFF_FFFF) | (1L << 52);
        int shift = Math.Max(exponent, 1) - 1075;
        BigInteger magnitude = mantissa << Math.Max(shift, 0);
        if (shift < 0)
        {
            BigInteger below = BigInteger.One << -shift;
            if (!(mantissa % below).IsZero)
            {
                return null;
            }

            magnitude = mantissa / below;
        }

        return bits < 0 ? -magnitude : magnitude;
    }

    // A decimal is a 96-bit integer divided by a power of ten.
    private static BigInteger? Scaled(decimal number)
    {
        int[] parts = decimal.GetBits(number);
        BigInteger integer = (uint)parts[0] | ((BigInteger)(uint)parts[1] << 32) | ((BigInteger)(uint)parts[2] << 64);
        BigInteger power = BigInteger.Pow(10, (parts[3] >> 16) & 0xFF);
        if (!(integer % power).IsZero)
        {
            return null;
        }

        return parts[3] < 0 ? -(integer / power) : integer / power;
    }

    // Into every PLC integer type, a number of any CLR type is taken exactly
    // when it is whole and within the type's range, and then arrives in the
    // tag's own CLR type as the same number; anything else is refused. Checked
    // against BigInteger, with each range's ends drawn often. A float or a
    // double passed through a narrower decimal would arrive rounded, a range
    // wrong by one would wrap or refuse a value the PLC holds.
    [Theory]
    [MemberData(nameof(PlcIntegers.Types), MemberType = typeof(PlcIntegers))]
    public void IntoAnIntegerTag_ANumberArrivesExactly_OrIsRefused(PlcType type)
    {
        (_, BigInteger min, BigInteger max, Type clr) = PlcIntegers.Of(type);

        Numbers.Sample(value =>
        {
            BigInteger? exactly = Exactly(value);
            if (exactly is { } whole && whole >= min && whole <= max)
            {
                object arrived = PlcConvert.ToPlc(value, type, null, "x");
                Assert.IsType(clr, arrived);
                Assert.Equal(whole, Exactly(arrived));
            }
            else
            {
                TransactionException error = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(value, type, null, "x"));
                Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
            }
        }, iter: 2000);
    }

    // Whole numbers that fall between two floats or two doubles: the first
    // past 2^24 and 2^53, and the ones just above a midpoint between two
    // floats, which a first rounding to a double moves onto the midpoint, so
    // that rounding again to a float goes the wrong way.
    private static readonly BigInteger[] Ties =
    [
        (BigInteger.One << 24) + 1,
        (BigInteger.One << 53) + 1,
        (BigInteger.One << 60) + (BigInteger.One << 36) + 1,
        -((BigInteger.One << 60) + (BigInteger.One << 36) + 1),
        (BigInteger.One << 62) + (BigInteger.One << 38) + 1,
        (BigInteger.One << 63) + (BigInteger.One << 39) + 1,
    ];

    // A whole number into a single or a double is the nearest value the type
    // holds, from every CLR integer type and from a decimal: closer than both
    // of its neighbours.
    // Rounding is the one loss the conversion allows, since these types are
    // approximate; a value farther than the nearest is a value the PLC was
    // never sent.
    [Fact]
    public void IntoARealTag_AWholeNumberIsTheNearestTheTypeHolds()
    {
        Gen<object> wholes = Gen.Select(
                Gen.Frequency((3, PlcIntegers.Near), (1, Gen.Int[0, Ties.Length - 1].Select(index => Ties[index]))),
                Gen.Int[0, 8])
            .Select(As).Where(value => value is not null)!;

        wholes.Sample(value =>
        {
            BigInteger number = Exactly(value)!.Value;

            float single = (float)PlcConvert.ToPlc(value, TestTypes.Ratio, null, "x");
            BigInteger nearSingle = BigInteger.Abs(new BigInteger(single) - number);
            Assert.True(nearSingle <= BigInteger.Abs(new BigInteger(MathF.BitIncrement(single)) - number), $"{value} became {single}.");
            Assert.True(nearSingle <= BigInteger.Abs(new BigInteger(MathF.BitDecrement(single)) - number), $"{value} became {single}.");

            double real = (double)PlcConvert.ToPlc(value, TestTypes.Measure, null, "x");
            BigInteger nearReal = BigInteger.Abs(new BigInteger(real) - number);
            Assert.True(nearReal <= BigInteger.Abs(new BigInteger(Math.BitIncrement(real)) - number), $"{value} became {real}.");
            Assert.True(nearReal <= BigInteger.Abs(new BigInteger(Math.BitDecrement(real)) - number), $"{value} became {real}.");
        }, iter: 2000);
    }

    // An array is converted element by element into an array of its tag's
    // CLR type; tried with longs into a 16-bit type, doubles into a single,
    // strings into a text of 5 and bytes into a binary type. Risk: an array handed to the server in a
    // CLR type it maps to another OPC UA type, or with one element changed.
    [Fact]
    public void AnArray_BecomesAnArrayOfItsTagsType()
    {
        Assert.Equal(new short[] { 1, -2, 3 }, PlcConvert.ToPlc(new long[] { 1, -2, 3 }, new DatumShape(TestTypes.Small, null, 3), "x", intoTag: true));
        Assert.Equal((float[])[0.5f, 2f], PlcConvert.ToPlc((double[])[0.5d, 2d], new DatumShape(TestTypes.Ratio, null, 2), "x", intoTag: true));
        Assert.Equal((string[])["ab", ""], PlcConvert.ToPlc((string[])["ab", ""], new DatumShape(TestTypes.Note, 5, 2), "x", intoTag: true));
        Assert.Equal(new byte[] { 7, 8 }, PlcConvert.ToPlc(new byte[] { 7, 8 }, new DatumShape(TestTypes.Octet, null, 2), "x", intoTag: true));
    }

    // An array already of the tag's CLR type, of a type whose every value
    // fits, goes on without a copy; one that must be checked element by
    // element is copied. Tried with a short[] for a 16-bit type (same
    // array), a char[] for a type of every character (same) and for one of
    // ASCII (a new one), and a float[] for a single (a new one). Risk: 65 535
    // elements copied on every run for nothing, or a NaN or a character the
    // tag cannot hold let through by a shortcut.
    [Fact]
    public void AnArrayAlreadyOfItsType_IsNotCopied_UnlessItMustBeChecked()
    {
        short[] ints = [1, 2];
        char[] letters = ['a', 'b'];
        float[] reals = [1f, 2f];

        Assert.Same(ints, PlcConvert.ToPlc(ints, new DatumShape(TestTypes.Small, null, 2), "x", intoTag: true));
        Assert.Same(letters, PlcConvert.ToPlc(letters, new DatumShape(TestTypes.Glyph, null, 2), "x", intoTag: true));
        Assert.NotSame(letters, PlcConvert.ToPlc(letters, new DatumShape(TestTypes.Letter, null, 2), "x", intoTag: true));
        Assert.NotSame(reals, PlcConvert.ToPlc(reals, new DatumShape(TestTypes.Ratio, null, 2), "x", intoTag: true));
    }

    // Into a tag an array takes exactly its elements, the ones its range
    // writes; a datum takes at most as many, as a shorter varbinary does.
    // Tried with 2 and 4 bytes for 3 into a tag (both refused), 2 into a
    // datum (kept as 2), 4 into a datum (refused). Risk: elements of the PLC
    // left as they were, or written past the range, without an error.
    [Fact]
    public void AnArray_TakesExactlyItsElementsIntoATag_AndAtMostIntoADatum()
    {
        var shape = new DatumShape(TestTypes.Octet, null, 3);

        Assert.Equal(ErrorCode.ValueNotConvertible, Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(new byte[] { 1, 2 }, shape, "x", intoTag: true)).Error.Code);
        Assert.Equal(ErrorCode.ValueNotConvertible, Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(new byte[] { 1, 2, 3, 4 }, shape, "x", intoTag: true)).Error.Code);
        Assert.Equal(new byte[] { 1, 2 }, PlcConvert.ToPlc(new byte[] { 1, 2 }, shape, "x", intoTag: false));
        Assert.Equal(ErrorCode.ValueNotConvertible, Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(new byte[] { 1, 2, 3, 4 }, shape, "x", intoTag: false)).Error.Code);
    }

    // An array with one element its tag cannot hold, or a single value where
    // an array is expected, stops the run and names the element; tried with
    // 40 000 in a 16-bit array, NaN in a single's array, a text too long
    // for a length of 2 and a lone int. Risk: one element wrapped or dropped while the
    // others go through.
    [Theory]
    [InlineData("int")]
    [InlineData("real")]
    [InlineData("text")]
    [InlineData("single")]
    public void AnArrayWithAnElementThatDoesNotFit_IsRefused(string which)
    {
        (object value, DatumShape shape) = which switch
        {
            "int" => ((object)new[] { 1, 40_000 }, new DatumShape(TestTypes.Small, null, 2)),
            "real" => (new[] { 1f, float.NaN }, new DatumShape(TestTypes.Ratio, null, 2)),
            "text" => (new[] { "ok", "lungo" }, new DatumShape(TestTypes.Note, 2, 2)),
            _ => (5, new DatumShape(TestTypes.Small, null, 1)),
        };

        TransactionException error = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(value, shape, "'x'", intoTag: true));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
        if (which != "single")
        {
            Assert.Contains("'x'[1]", error.Error.Detail, StringComparison.Ordinal);
        }
    }

    // A datum goes to a database in its form's CLR type, but a time of day,
    // which a PLC counts in milliseconds, as the TimeSpan it is; a duration
    // stays the milliseconds it counts, as a whole number does. Risk: a time
    // of day sent as a count that a time parameter refuses, or a duration
    // sent as a time of day, which holds no negative duration nor one of a
    // day or more.
    [Fact]
    public void ForTheDatabase_ATimeOfDayIsATimeSpan_AndNothingElseChanges()
    {
        Assert.Equal(TimeSpan.FromHours(10.5), PlcConvert.ForDatabase(37_800_000u, TestTypes.Clock));
        Assert.Equal(-2000, PlcConvert.ForDatabase(-2000, TestTypes.Span));
        Assert.Equal(37_800_000u, PlcConvert.ForDatabase(37_800_000u, TestTypes.Tally));
        Assert.Equal(-2000, PlcConvert.ForDatabase(-2000, TestTypes.Count));
        Assert.Null(PlcConvert.ForDatabase(null, TestTypes.Span));
    }

    // What lies below a time of day's millisecond is dropped, never rounded,
    // the rule for every type with a step: a database's time(7) reaches a time of day
    // tag without failing, and its last millisecond is the one it was in.
    // Risk: every time(7) with a fraction stopping the run, or a value
    // rounded up into the next millisecond, or past midnight.
    [Fact]
    public void ATimeOfDayFinerThanAMillisecond_IsCutToIt()
    {
        TimeSpan fine = TimeSpan.FromMilliseconds(37_800_000) + TimeSpan.FromTicks(9_999);
        TimeSpan lastOfTheDay = TimeSpan.FromDays(1) - TimeSpan.FromTicks(1);

        Assert.Equal(37_800_000u, PlcConvert.ToPlc(fine, TestTypes.Clock, null, "x"));
        Assert.Equal(86_399_999u, PlcConvert.ToPlc(lastOfTheDay, TestTypes.Clock, null, "x"));
    }

    // Whatever value a procedure's output or a datum holds, of any CLR type
    // and at any edge, moving it into any PLC type, alone or as an array into
    // a tag or a datum, gives a value the type admits or ValueNotConvertible.
    // Any other exception would stop the run without the reason the PLC is
    // told for every other value that does not fit.
    [Fact]
    public void AnyValue_FitsOrIsRefusedWithAReason()
    {
        IReadOnlyList<PlcType> types = TestTypes.Instance.All;

        Gen.Select(ValueFuzz.Any(), Gen.Int[0, types.Count - 1], Gen.Int[0, 2], Gen.Bool).Sample((value, type, form, intoTag) =>
        {
            var shape = new DatumShape(types[type], form == 1 ? 3 : null, form == 2 ? 2 : null);
            object? moved = null;

            Exception? error = Record.Exception(() => moved = PlcConvert.ToPlc(value, shape, "x", intoTag));

            Assert.True(error is null or TransactionException { Error.Code: ErrorCode.ValueNotConvertible }, error?.ToString());
            Assert.True(error is not null || shape.Elements is not null || shape.Type.Admits(moved!));
        }, iter: 20_000);
    }
}
