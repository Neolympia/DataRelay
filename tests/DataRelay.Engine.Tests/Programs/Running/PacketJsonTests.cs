using CsCheck;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Running;

// A packet is a contract with whoever writes the stored procedures: these
// tests pin how each PLC value looks in the JSON and what comes back from it.
public sealed class PacketJsonTests
{
    // Dates arrive as ISO 8601 and only as that: "03/04/2026" would be read as
    // one day or another depending on who wrote it.
    [Theory]
    [InlineData("""{"X": "2026-04-03"}""", "Day", 2026, 4, 3, 0, 0, 0)]
    [InlineData("""{"X": "2026-04-03T10:30:15"}""", "Stamp", 2026, 4, 3, 10, 30, 15)]
    [InlineData("""{"X": "2026-04-03T10:30:15.25"}""", "Stamp", 2026, 4, 3, 10, 30, 15)]
    public void ADateInIso8601_IsRead(string json, string typeName, int year, int month, int day, int hour, int minute, int second)
    {
        PlcType type = TestTypes.Named(typeName)!;

        var read = (DateTime)PacketJson.Take(PacketJson.ReadObject(json, "Esito"), "X", new DatumShape(type, null));

        Assert.Equal(new DateTime(year, month, day, hour, minute, second), read.AddTicks(-(read.Ticks % TimeSpan.TicksPerSecond)));
    }

    public static TheoryData<PlcType, object, int?, int?> Values => new()
    {
        { TestTypes.Flag, true, null, null },
        { TestTypes.Tiny, (sbyte)-5, null, null },
        { TestTypes.Level, (byte)200, null, null },
        { TestTypes.Small, (short)-1234, null, null },
        { TestTypes.Half, (ushort)60000, null, null },
        { TestTypes.Count, 123456789, null, null },
        { TestTypes.Tally, 4000000000u, null, null },
        { TestTypes.Large, -9000000000L, null, null },
        { TestTypes.Huge, 18000000000000000000ul, null, null },
        { TestTypes.Ratio, 12.5f, null, null },
        { TestTypes.Measure, 0.1d, null, null },
        { TestTypes.Glyph, 'è', null, null },
        { TestTypes.Prose, "Pezzo già controllato", 21, null }, // as long as the tag
        { TestTypes.Day, new DateTime(2026, 9, 25), null, null },
        { TestTypes.Stamp, new DateTime(2026, 9, 25, 10, 30, 15, 250), null, null },
        { TestTypes.Stamp, new DateTime(2026, 9, 25, 10, 30, 15).AddTicks(1_234_567), null, null },
        { TestTypes.Clock, 37815250u, null, null },
        { TestTypes.Span, 90000, null, null },
        { TestTypes.Octet, new byte[] { 1, 2, 250 }, null, 3 },
        { TestTypes.Level, new byte[] { 1, 2, 250 }, null, 3 },
        { TestTypes.Small, (short[])[-1234, 0, 32767], null, 3 },
        { TestTypes.Measure, (double[])[0.1d], null, 1 },
        { TestTypes.Prose, (string[])["Pezzo", "già controllato"], 64, 2 },
        { TestTypes.Stamp, new[] { new DateTime(2026, 9, 25, 10, 30, 15).AddTicks(1_234_567), new DateTime(1980, 1, 1) }, null, 2 },
        { TestTypes.Clock, (uint[])[37815250u, 0u], null, 2 },
    };

    // Every PLC type has a JSON form in a packet, and so has an array of each,
    // and a value put into a packet comes back as the same value in the tag's
    // own type; a form that lost or changed a value would hand the PLC
    // something other than what the procedure was given.
    [Theory]
    [MemberData(nameof(Values))]
    public void EveryValue_ComesBackAsTheTagsOwnType(PlcType type, object value, int? maxLength, int? elements)
    {
        string json = PacketJson.Write([new PacketValue("X", type, value)]);

        object back = PacketJson.Take(PacketJson.ReadObject(json, "Esito"), "X", new DatumShape(type, maxLength, elements));

        Assert.Equal(value.GetType(), back.GetType());
        Assert.Equal(value, back);
    }

    // Every form a packet can carry; Octet stands for an array of bytes.
    public static TheoryData<PlcType> PacketTypes => new()
    {
        TestTypes.Flag, TestTypes.Tiny, TestTypes.Level, TestTypes.Small, TestTypes.Half, TestTypes.Count,
        TestTypes.Tally, TestTypes.Large, TestTypes.Huge, TestTypes.Ratio, TestTypes.Measure, TestTypes.Glyph,
        TestTypes.Prose, TestTypes.Octet, TestTypes.Day, TestTypes.Stamp, TestTypes.Clock,
        TestTypes.Span,
    };

    // For every packet type, any value the tag can hold goes into a packet
    // and comes back equal and of the same CLR type, extremes included; a
    // value altered only at the edge of its range (a long through a double, a
    // lost tick) would reach the PLC wrong without any error.
    [Theory]
    [MemberData(nameof(PacketTypes))]
    public void AnyValueOfAType_ComesBackTheSame(PlcType type)
    {
        int? maxLength = type.Name is nameof(TestTypes.Prose) ? 254 : null;

        ValuesOf(type).Sample(value =>
        {
            string json = PacketJson.Write([new PacketValue("X", type, value)]);
            int? elements = value is byte[] bytes ? bytes.Length : null;

            object back = PacketJson.Take(PacketJson.ReadObject(json, "Esito"), "X", new DatumShape(type, maxLength, elements));

            Assert.Equal(value.GetType(), back.GetType());
            Assert.Equal(value, back);
        }, iter: 300);
    }

    private static Gen<object> ValuesOf(PlcType type) => type.Name switch
    {
        nameof(TestTypes.Flag) => Gen.Bool.Select(value => (object)value),
        nameof(TestTypes.Tiny) => Gen.SByte.Select(value => (object)value),
        nameof(TestTypes.Level) => Gen.Byte.Select(value => (object)value),
        nameof(TestTypes.Small) => Gen.Short.Select(value => (object)value),
        nameof(TestTypes.Half) => Gen.UShort.Select(value => (object)value),
        nameof(TestTypes.Count) => Gen.Int.Select(value => (object)value),
        nameof(TestTypes.Tally) => Gen.UInt.Select(value => (object)value),
        nameof(TestTypes.Large) => Gen.Long.Select(value => (object)value),
        nameof(TestTypes.Huge) => Gen.ULong.Select(value => (object)value),
        nameof(TestTypes.Ratio) => Gen.Float.Where(float.IsFinite).Select(value => (object)value),
        nameof(TestTypes.Measure) => Gen.Double.Where(double.IsFinite).Select(value => (object)value),
        nameof(TestTypes.Glyph) => Gen.Char.Where(value => !char.IsSurrogate(value)).Select(value => (object)value),
        nameof(TestTypes.Prose) => Gen.Char.Where(value => !char.IsSurrogate(value)).Array[0, 254].Select(chars => (object)new string(chars)),
        nameof(TestTypes.Octet) => Gen.Byte.Array[1, 254].Select(bytes => (object)bytes),
        nameof(TestTypes.Day) => Gen.DateTime[type.Earliest, type.Latest].Select(value => (object)value.Date),
        nameof(TestTypes.Stamp) => Gen.DateTime[type.Earliest, type.Latest].Select(value => (object)value),
        nameof(TestTypes.Clock) => Gen.UInt[0, 86_399_999].Select(value => (object)value),
        nameof(TestTypes.Span) => Gen.Int.Select(value => (object)value),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No generator for this type."),
    };

    // Each kind of value goes into a packet in one agreed form, the one whoever
    // writes the procedure reads and writes back: a bit as true or false, a
    // number as itself, a date, a moment and a time of day as ISO text, a
    // duration as its milliseconds, bytes as base64, an array as a JSON array.
    // Risk: a changed form that breaks every procedure written against it.
    [Fact]
    public void Values_LookInTheJsonAsAgreed()
    {
        string json = PacketJson.Write(
        [
            new PacketValue("Ok", TestTypes.Flag, true),
            new PacketValue("Peso", TestTypes.Ratio, 12.5f),
            new PacketValue("Giorno", TestTypes.Day, new DateTime(2026, 9, 25)),
            new PacketValue("Quando", TestTypes.Stamp, new DateTime(2026, 9, 25, 10, 30, 0)),
            new PacketValue("Ora", TestTypes.Clock, 37800000u),
            new PacketValue("Durata", TestTypes.Span, 1500),
            new PacketValue("Dati", TestTypes.Octet, new byte[] { 1, 2 }),
            new PacketValue("Pesi", TestTypes.Ratio, (float[])[12.5f, 3f])
        ]);

        Assert.Equal(
            """{"Ok":true,"Peso":12.5,"Giorno":"2026-09-25","Quando":"2026-09-25T10:30:00","Ora":"10:30:00.000","Durata":1500,"Dati":"AQI=","Pesi":[12.5,3]}""",
            json);
    }

    // Text goes into a packet as itself, escaped only where JSON requires it
    // (quote, backslash, control characters) and, beyond the Basic
    // Multilingual Plane, as a surrogate pair, which every JSON reader reads
    // back: escaping every non-ASCII or HTML-sensitive character as \uXXXX
    // would hand the database a packet of text in another alphabet six times
    // its size. Tried with é, €, 中, <, &, ' as themselves, a quote, a
    // backslash and U+0001 escaped, and an emoji as its pair.
    [Fact]
    public void Text_GoesAsItself_EscapedOnlyWhereJsonRequires()
    {
        string json = PacketJson.Write([new PacketValue("T", TestTypes.Prose, "é€中<&'\"\\\u0001😀")]);

        Assert.Equal("""{"T":"é€中<&'\"\\\u0001\uD83D\uDE00"}""", json);
    }

    // A bit comes from JSON's true and false and from the 0 and 1 a database
    // writes for its own bit. Refused, every procedure returning a bit column
    // would fail its run; read the wrong way, the PLC would get the opposite.
    [Theory]
    [InlineData("""{"X": true}""", true)]
    [InlineData("""{"X": false}""", false)]
    [InlineData("""{"X": 1}""", true)]
    [InlineData("""{"X": 0}""", false)]
    public void ABit_IsReadFromABooleanOrFromZeroAndOne(string json, bool expected)
    {
        Assert.Equal(expected, PacketJson.Take(PacketJson.ReadObject(json, "Esito"), "X", new DatumShape(TestTypes.Flag, null)));
    }

    // A datum with no value goes into a packet as null, and an exact decimal
    // with all its digits: left out or rounded, the procedure would take
    // another value for the one the run held.
    [Fact]
    public void NoValueAndAnExactDecimal_GoIntoJsonAsTheyAre()
    {
        string json = PacketJson.Write([new PacketValue("A", TestTypes.Count, null), new PacketValue("B", TestTypes.Measure, 1.10m)]);

        Assert.Equal("""{"A":null,"B":1.10}""", json);
    }

    // Keys of a returned packet are matched without regard to case: a
    // procedure may spell a key differently from the program, and a
    // case-sensitive match would fail the run over a capital letter.
    [Fact]
    public void Keys_AreMatchedWithoutRegardToCase()
    {
        ReturnedPacket packet = PacketJson.ReadObject("""{"orderid": 42}""", "Esito");

        Assert.Equal(42, PacketJson.Take(packet, "OrderId", new DatumShape(TestTypes.Count, null)));
    }

    // A key the program asks for and the packet lacks is reported with its
    // own error code, apart from a malformed or unfitting value, so the PLC
    // and the integrator can tell a missing key from a bad one.
    [Fact]
    public void AMissingKey_IsAnErrorOfItsOwn()
    {
        ReturnedPacket packet = PacketJson.ReadObject("""{"A": 1}""", "Esito");

        TransactionException error = Assert.Throws<TransactionException>(() => PacketJson.Take(packet, "B", new DatumShape(TestTypes.Count, null)));

        Assert.Equal(ErrorCode.PacketKeyMissing, error.Error.Code);
    }

    // Text a procedure returns is a packet only if it is a JSON object: empty
    // text, invalid JSON, arrays and scalars are refused with their own code
    // instead of being read as something else.
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("42")]
    public void ATextThatIsNotAJsonObject_IsNotAPacket(string text)
    {
        TransactionException error = Assert.Throws<TransactionException>(() => PacketJson.ReadObject(text, "Esito"));

        Assert.Equal(ErrorCode.PacketNotJson, error.Error.Code);
    }

    // A returned packet is read up to its longest length and refused past it
    // before it is parsed, with its own code: tried at the limit and one
    // character over, with a text that is no JSON. Risk: one station's database
    // taking the memory of the process that runs them all.
    [Fact]
    public void APacketPastTheLongest_IsRefusedBeforeItIsRead()
    {
        string longest = $$"""{"A": "{{new string('x', PacketJson.MaxReturned - 9)}}"}""";
        Assert.Equal(PacketJson.MaxReturned, longest.Length);
        Assert.Equal(longest, PacketJson.ReadObject(longest, "@Esito").Text);

        TransactionException error = Assert.Throws<TransactionException>(() => PacketJson.ReadObject(new string('x', PacketJson.MaxReturned + 1), "@Esito"));

        Assert.Equal(ErrorCode.PacketTooLarge, error.Error.Code);
    }

    // A whole number is taken into a whole tag however JSON writes it: with
    // zeros after the point, as SQL Server writes a decimal, or with an
    // exponent, as it writes a float. Risk: a procedure whose value is right
    // fails every run for the way FOR JSON writes its column's type, while
    // the same value as an output parameter passes.
    [Theory]
    [InlineData("5.00", "Count", 5)]
    [InlineData("5.000000000000000e+000", "Count", 5)]
    [InlineData("-3.2768e4", "Small", (short)-32768)]
    [InlineData("50e-1", "Level", (byte)5)]
    [InlineData("0.0000", "Tally", 0u)]
    [InlineData("0e999999999", "Count", 0)]
    [InlineData("9223372036854775807.0", "Large", long.MaxValue)]
    [InlineData("18446744073709551615.00", "Huge", ulong.MaxValue)]
    [InlineData("1.0", "Flag", true)]
    [InlineData("0.0", "Flag", false)]
    public void AWholeNumber_IsTakenHoweverItIsWritten(string written, string typeName, object expected)
    {
        ReturnedPacket packet = PacketJson.ReadObject($$"""{"X": {{written}}}""", "Esito");

        Assert.Equal(expected, PacketJson.Take(packet, "X", new DatumShape(TestTypes.Named(typeName)!, null)));
    }

    // A number goes into a single-precision tag as the nearest value the tag
    // holds, rounded once. Risk: rounded to double precision first, a number
    // just past the middle between two values lands on the wrong one.
    [Fact]
    public void ANumberIntoARealTag_IsRoundedOnce()
    {
        ReturnedPacket packet = PacketJson.ReadObject("""{"X": 1.00000017881393432617187499}""", "Esito");

        Assert.Equal(1.00000011920928955078125f, PacketJson.Take(packet, "X", new DatumShape(TestTypes.Ratio, null)));
    }

    // A value in a packet is taken only if it fits the tag whole: null, out
    // of range, of another kind, too long, a date or time not written in the
    // agreed form, a moment with an offset from UTC (Z included), whose
    // offset the PLC's moment has no room for, or an array of other than exactly the tag's elements (or
    // with one element that does not fit) is refused, never truncated,
    // wrapped, padded or guessed, since the PLC would take it for the real
    // value.
    [Theory]
    [InlineData("""{"X": null}""", "Count", null, null)]
    [InlineData("""{"X": 40000}""", "Small", null, null)]
    [InlineData("""{"X": -32769}""", "Small", null, null)]
    [InlineData("""{"X": 128}""", "Tiny", null, null)]
    [InlineData("""{"X": -129}""", "Tiny", null, null)]
    [InlineData("""{"X": 256}""", "Level", null, null)]
    [InlineData("""{"X": -1}""", "Level", null, null)]
    [InlineData("""{"X": 65536}""", "Half", null, null)]
    [InlineData("""{"X": -1}""", "Half", null, null)]
    [InlineData("""{"X": 2147483648}""", "Count", null, null)]
    [InlineData("""{"X": -2147483649}""", "Span", null, null)]
    [InlineData("""{"X": 4294967296}""", "Tally", null, null)]
    [InlineData("""{"X": 9223372036854775808}""", "Large", null, null)]
    [InlineData("""{"X": 18446744073709551616}""", "Huge", null, null)]
    [InlineData("""{"X": 1e39}""", "Ratio", null, null)]
    [InlineData("""{"X": 1e999}""", "Measure", null, null)]
    [InlineData("""{"X": 1.5}""", "Count", null, null)]
    [InlineData("""{"X": 5.00000000000000000000000000000000000001}""", "Count", null, null)]
    [InlineData("""{"X": 1e-400}""", "Count", null, null)]
    [InlineData("""{"X": 1e999999999}""", "Count", null, null)]
    [InlineData("""{"X": 0.5}""", "Flag", null, null)]
    [InlineData("""{"X": -1}""", "Tally", null, null)]
    [InlineData("""{"X": "troppo lungo"}""", "Note", 5, null)]
    [InlineData("""{"X": 2}""", "Flag", null, null)]
    [InlineData("""{"X": "dodici"}""", "Count", null, null)]
    [InlineData("""{"X": "ieri"}""", "Day", null, null)]
    [InlineData("""{"X": "03/04/2026"}""", "Day", null, null)]
    [InlineData("""{"X": "4 March 2026"}""", "Stamp", null, null)]
    [InlineData("""{"X": "2026-04-03T10:30:15+01:00"}""", "Stamp", null, null)]
    [InlineData("""{"X": "2026-04-03T10:30:15.25Z"}""", "Stamp", null, null)]
    [InlineData("""{"X": "-01:00:00"}""", "Clock", null, null)]
    [InlineData("""{"X": "1.02:00:00"}""", "Clock", null, null)]
    [InlineData("""{"X": [1, 2]}""", "Small", null, 3)]
    [InlineData("""{"X": [1, 2, 3, 4]}""", "Small", null, 3)]
    [InlineData("""{"X": 1}""", "Small", null, 1)]
    [InlineData("""{"X": [1, 40000]}""", "Small", null, 2)]
    [InlineData("""{"X": [1, null]}""", "Small", null, 2)]
    [InlineData("""{"X": ["ok", "troppo lungo"]}""", "Note", 5, 2)]
    [InlineData("""{"X": "AQI="}""", "Octet", null, 3)]
    [InlineData("""{"X": [1, 2]}""", "Octet", null, 2)]
    public void AValueThatDoesNotFitTheTag_IsRefused(string json, string typeName, int? maxLength, int? elements)
    {
        PlcType type = TestTypes.Named(typeName)!;

        ReturnedPacket packet = PacketJson.ReadObject(json, "Esito");

        TransactionException error = Assert.Throws<TransactionException>(() => PacketJson.Take(packet, "X", new DatumShape(type, maxLength, elements)));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // A number JSON cannot represent (NaN, infinity) is refused when a packet
    // is written, because dropping it or writing it as text would hand the
    // procedure a value the PLC never held.
    [Fact]
    public void ANumberThatIsNotFinite_CannotGoIntoJson()
    {
        TransactionException error = Assert.Throws<TransactionException>(() =>
            PacketJson.Write([new PacketValue("X", TestTypes.Measure, double.NaN)]));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // A packet that came back empty or blank is refused saying it came back
    // empty, for the parameter as the database writes it, apart from JSON that
    // does not parse: the integrator reads what is wrong from the text. Risk:
    // an empty output parameter reported as a syntax error in JSON that is
    // not there, which sends the integrator to look for a typo.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void AnEmptyPacket_SaysItCameBackEmpty(string? text)
    {
        TransactionException error = Assert.Throws<TransactionException>(() => PacketJson.ReadObject(text, "@Esito"));

        Assert.Equal((ErrorCode.PacketNotJson, "@Esito came back empty."), (error.Error.Code, error.Error.Detail));
    }

    // A value that does not fit its tag is refused with the exception that
    // refused it kept beside the error, and a value refused by a rule of the
    // engine alone (a null) with none. Risk: the cause of a refusal lost
    // from the log, or one invented where there is none.
    [Fact]
    public void ARefusalByAnException_KeepsItAsTheCause()
    {
        ReturnedPacket packet = PacketJson.ReadObject("""{"X": 40000, "Y": null}""", "Esito");

        TransactionException overflow = Assert.Throws<TransactionException>(() => PacketJson.Take(packet, "X", new DatumShape(TestTypes.Small, null)));
        TransactionException none = Assert.Throws<TransactionException>(() => PacketJson.Take(packet, "Y", new DatumShape(TestTypes.Small, null)));

        Assert.IsType<OverflowException>(overflow.InnerException);
        Assert.Null(none.InnerException);
    }

    // A time of day goes into a packet as hours, minutes, seconds and
    // milliseconds whatever whole-number type the value has in the run (the
    // run keeps one of any width), and not as the number of milliseconds.
    // Risk: a time of day reaching the procedure as a number when it was held
    // in a type other than the PLC's own, where the procedure reads text.
    [Theory]
    [InlineData((sbyte)100)]
    [InlineData((byte)100)]
    [InlineData((short)100)]
    [InlineData((ushort)100)]
    [InlineData(100)]
    [InlineData(100u)]
    [InlineData(100L)]
    public void ATimeOfDay_GoesAsTimeWhateverWholeNumberHoldsIt(object value)
    {
        Assert.Equal("""{"X":"00:00:00.100"}""", PacketJson.Write([new PacketValue("X", TestTypes.Clock, value)]));
    }
}
