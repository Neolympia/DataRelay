using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

// A parameter's type as SQL Server writes it: what reads as one, what a value
// becomes on its way in, and the form of a new datum it fills.
public sealed class SqlTypeTests
{
    // The SQL types as a database writes them, in any case and with their
    // length or precision, are understood, up to the largest the database
    // allows: a precision from 1 to 38 with a scale up to the precision, a
    // length up to 8000; a type that failed to parse would make a valid
    // program unusable.
    [Theory]
    [InlineData("int")]
    [InlineData("NVARCHAR(64)")]
    [InlineData("nvarchar(max)")]
    [InlineData("decimal(10,2)")]
    [InlineData("datetime2(7)")]
    [InlineData("bit")]
    [InlineData("decimal(1)")]
    [InlineData("decimal(1,1)")]
    [InlineData("decimal(5,5)")]
    [InlineData("decimal(38)")]
    [InlineData("nvarchar(8000)")]
    [InlineData("varbinary(8000)")]
    public void SqlType_AsTheDatabaseWritesIt_IsRead(string text)
    {
        Assert.True(SqlType.TryParse(text, out _));
    }

    // Every name the parser reads is a type with a form and a family, each
    // chosen for it: none falls to a default. Risk: a type added to the names
    // and taken in silence for another kind, or failing only when a station
    // first uses it.
    [Fact]
    public void EveryTypeTheParserReads_HasAFormAndAFamily()
    {
        foreach (string name in SqlType.Written)
        {
            Assert.True(SqlType.TryParse(name, out SqlType? type), name);
            Assert.True(Enum.IsDefined(type.Form), name);
            Assert.True(Enum.IsDefined(type.Family), name);
        }
    }

    // A value goes into a parameter only as it is: a whole number within its
    // type's range, a decimal within its whole digits, a finite float that a
    // real holds, a text or bytes within the size, a datetime from 1753.
    // A text is no whole number nor a decimal, and a bit holds whatever a PLC's
    // value becomes. Risk: a value SqlClient refuses inside the call, or a text
    // or bytes it cuts short in silence, reaching the procedure changed.
    [Theory]
    [MemberData(nameof(ValuesAgainstParameters))]
    public void AValue_IsHeldOnlyWithinItsParameter(string sql, object value, bool held)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        Assert.Equal(held, type.Holds(value));
    }

    public static TheoryData<string, object, bool> ValuesAgainstParameters() => new()
    {
        { "tinyint", (byte)255, true },
        { "tinyint", (short)-1, false },
        { "tinyint", 256, false },
        { "smallint", (short)-32768, true },
        { "smallint", 32768, false },
        { "int", 2147483648L, false },
        { "bigint", (decimal)ulong.MaxValue, false },
        { "real", 1e39, false },
        { "real", 3.5f, true },
        { "float", double.NaN, false },
        { "decimal(4,2)", 99.99m, true },
        { "decimal(4,2)", 100m, false },
        { "decimal(4,2)", 100.0, false },
        { "decimal(38,0)", 1e30, false },
        { "decimal(38,0)", (decimal)ulong.MaxValue, true },
        { "nvarchar(3)", "abc", true },
        { "nvarchar(3)", "abcd", false },
        { "char(2)", "abc", false },
        { "nvarchar(max)", new string('x', 10_000), true },
        { "varbinary(2)", new byte[3], false },
        { "varbinary(max)", new byte[9000], true },
        { "datetime", new DateTime(1753, 1, 1), true },
        { "datetime", new DateTime(1752, 12, 31), false },
        { "datetime2", new DateTime(1, 1, 1), true },
        { "int", "x", false },
        { "decimal(10,2)", "x", false },
        { "bit", (byte)2, true },
    };

    // An output's two ends are held by a parameter of the output's own type,
    // however wide (a decimal keeps its digits), and by a wider one, but not
    // both by a narrower one: a decimal(10,2) into a decimal(5,2), a
    // decimal(20,0) into a bigint, an int into a smallint. A text or bytes
    // output has no ends to check, so a parameter of the same kind and size
    // holds it. Risk: a warning on every output passed on as it is, which
    // teaches to ignore it, or none where a run will stop, or a text or bytes
    // output that makes the check fail with an exception.
    [Theory]
    [InlineData("datetime", "datetime", true)]
    [InlineData("decimal(10,2)", "decimal(10,2)", true)]
    [InlineData("decimal(10,2)", "decimal(5,2)", false)]
    [InlineData("decimal(15,0)", "decimal(15,0)", true)]
    [InlineData("decimal(18,0)", "bigint", true)]
    [InlineData("decimal(20,0)", "bigint", false)]
    [InlineData("decimal(38,20)", "decimal(38,20)", true)]
    [InlineData("decimal(38,0)", "decimal(38,0)", true)]
    [InlineData("decimal(38,0)", "float", true)]
    [InlineData("smallint", "decimal(5,0)", true)]
    [InlineData("int", "smallint", false)]
    [InlineData("int", "float", true)]
    [InlineData("smallint", "float", true)]
    [InlineData("bigint", "real", true)]
    [InlineData("char(10)", "char(10)", true)]
    [InlineData("varchar(10)", "varchar(10)", true)]
    [InlineData("nchar(10)", "nchar(10)", true)]
    [InlineData("nvarchar(10)", "nvarchar(10)", true)]
    [InlineData("binary(10)", "binary(10)", true)]
    [InlineData("varbinary(10)", "varbinary(10)", true)]
    public void AnOutputsEnds_AreHeldByItsOwnTypeAndAWiderOne(string output, string parameter, bool held)
    {
        Assert.True(SqlType.TryParse(output, out SqlType? source));
        Assert.True(SqlType.TryParse(parameter, out SqlType? target));

        Assert.Equal(held, source.Ends.All(target.Holds));
    }

    // A fixed value the parameter does not hold is no value of it, refused
    // when the station is read. Risk: a station that reads well and fails
    // every run on its own constant.
    [Theory]
    [InlineData("tinyint", "256")]
    [InlineData("smallint", "-32769")]
    [InlineData("decimal(4,2)", "100")]
    [InlineData("nvarchar(3)", "abcd")]
    public void AFixedValueTheParameterDoesNotHold_IsNoValueOfIt(string sql, string text)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        Assert.Null(type.Literal(text));
    }

    // Text that is not a SQL Server type the parser reads (unknown names,
    // empty text, a size or precision of zero or out of range, arguments on a
    // type that takes none) is refused, so a typo is caught when the file is
    // read and not by the database.
    [Theory]
    [InlineData("integer")]
    [InlineData("nvarchar(0)")]
    [InlineData("decimal(40,2)")]
    [InlineData("int(4)")]
    [InlineData("")]
    [InlineData("decimal(300)")]
    [InlineData("decimal(10,300)")]
    [InlineData("decimal(0)")]
    [InlineData("decimal(39)")]
    [InlineData("decimal(5,6)")]
    [InlineData("nvarchar(8001)")]
    [InlineData("nvarchar(10,2)")]
    [InlineData("datetime2(3,1)")]
    public void SqlType_ThatIsNotOne_IsRefused(string text)
    {
        Assert.False(SqlType.TryParse(text, out _));
    }

    // A type that does not read is refused at its path with the provider's
    // own code, which the page has a text for, and the text written among its
    // values. Risk: a typo in a type reported under a code nobody translates,
    // or nowhere near the field.
    [Fact]
    public void AnUnknownType_IsRefusedWithTheProvidersCode()
    {
        List<ConfigurationError> errors = [];

        Assert.Null(new SqlParameterTypes().Parse("integer", "$.Type", errors));

        ConfigurationError error = Assert.Single(errors);
        Assert.Equal(("$.Type", SqlParameterTypes.TypeUnknown, "integer"), (error.Path, error.Code, error.Values!["text"]));
        Assert.Contains(SqlParameterTypes.TypeUnknown, new SqlServerProvider().Codes);
    }

    // A parameter is written with T-SQL's @ or without it, and both name the
    // same one; SQL Server's messages show it with the @. Risk: "@In" and "In"
    // taken for two parameters, or a message naming one the procedure's
    // author does not recognise.
    [Theory]
    [InlineData("In")]
    [InlineData("@In")]
    [InlineData(" @In ")]
    public void AParameter_IsNamedWithOrWithoutItsAt(string written)
    {
        var types = new SqlParameterTypes();

        Assert.Equal(("In", "@In"), (types.Named(written), types.Shown(types.Named(written))));
    }

    public static TheoryData<PlcType, object?, string, object?> ToParameters => new()
    {
        { TestTypes.Half, (ushort)65535, "int", 65535 },
        { TestTypes.Tally, 4_000_000_000u, "bigint", 4_000_000_000L },
        { TestTypes.Huge, ulong.MaxValue, "decimal(20,0)", 18_446_744_073_709_551_615m },
        { TestTypes.Tiny, (sbyte)-5, "smallint", (short)-5 },
        { TestTypes.Letter, 'A', "nchar(1)", "A" },
        { TestTypes.Flag, true, "int", 1 },
        { TestTypes.Flag, false, "int", 0 },
        { TestTypes.Clock, 37800000u, "time", TimeSpan.FromHours(10.5) },
        { TestTypes.Span, -90000, "bigint", -90000 },
        { TestTypes.Count, null, "int", null },
    };

    // What goes to a procedure arrives in the CLR type SqlClient takes for
    // the parameter: SQL Server has no unsigned integers, so each unsigned
    // PLC type goes up a width and the largest becomes a decimal, which holds
    // its whole range; a bit becomes 0 or 1, a time of day a time, a duration
    // the milliseconds it counts, a missing value null, which the executor sends as NULL. Any other type would fail
    // the call or overflow at the maximum.
    [Theory]
    [MemberData(nameof(ToParameters))]
    public void ToAParameter_EveryTypeArrivesInWhatSqlClientTakes(PlcType plc, object? value, string sqlType, object? expected)
    {
        Assert.True(SqlType.TryParse(sqlType, out SqlType? to));

        Assert.Equal(expected, to.ToDatabase(PlcConvert.ForDatabase(value, plc)));
    }

    // An output that becomes a new datum takes what its SQL type holds, in
    // the form of its values, named as written, with no controller's type: a
    // varchar(50) a text of 50, a decimal its decimal digits, a time a time of day,
    // bytes an array up to the longest the station's protocol carries. Risk:
    // a datum that cuts or changes the values the procedure returns.
    [Theory]
    [InlineData("bit", ValueForm.Bit, null, null)]
    [InlineData("tinyint", ValueForm.UInt8, null, null)]
    [InlineData("smallint", ValueForm.Int16, null, null)]
    [InlineData("int", ValueForm.Int32, null, null)]
    [InlineData("bigint", ValueForm.Int64, null, null)]
    [InlineData("real", ValueForm.Single, null, null)]
    [InlineData("float", ValueForm.Double, null, null)]
    [InlineData("decimal(10,2)", ValueForm.Decimal, null, null)]
    [InlineData("varchar(50)", ValueForm.Text, 50, null)]
    [InlineData("nvarchar(5)", ValueForm.Text, 5, null)]
    [InlineData("varbinary(max)", ValueForm.UInt8, null, TestProtocol.MaxArrayLength)]
    [InlineData("date", ValueForm.Date, null, null)]
    [InlineData("time", ValueForm.TimeOfDay, null, null)]
    [InlineData("datetime2", ValueForm.Moment, null, null)]
    [InlineData("datetimeoffset", ValueForm.MomentWithOffset, null, null)]
    public void AnOutput_BecomesADatumOfItsForm(string sql, ValueForm form, int? length, int? elements)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        DatumShape shape = DataTypes.OutputShape(type, sql, TestProtocol.MaxArrayLength);

        Assert.Equal((form, sql, length, elements), (shape.Type.Form, shape.Type.Name, shape.MaxLength, shape.Elements));
    }

    // A fixed value reads as the parameter's kind does: a bit as true, false,
    // 0 or 1, a number in the invariant culture, a text up to the declared
    // length; a date has no literal form yet. Risk: a value the procedure
    // receives changed, or a literal that cannot be passed accepted.
    [Theory]
    [InlineData("bit", "1", true)]
    [InlineData("bit", "false", false)]
    [InlineData("bit", "0", false)]
    [InlineData("bit", "2", null)]
    [InlineData("bit", "maybe", null)]
    [InlineData("int", "-42", -42L)]
    [InlineData("nvarchar(3)", "abc", "abc")]
    [InlineData("nvarchar(3)", "abcd", null)]
    [InlineData("int", "4.5", null)]
    [InlineData("date", "2026-01-01", null)]
    public void ALiteral_ReadsAsTheParametersKind(string sql, string text, object? expected)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        Assert.Equal(expected, type.Literal(text));
    }

    // Two types of the same kind and length are still two types: a varchar
    // and an nvarchar of 64 differ, so a block that writes the one for a
    // parameter declared the other is told. Risk: a comparison with the
    // signature that sees only what the engine sees of a type.
    [Fact]
    public void TwoTypesOfTheSameKindAndLength_AreNotEqual()
    {
        Assert.True(SqlType.TryParse("varchar(64)", out SqlType? narrow));
        Assert.True(SqlType.TryParse("nvarchar(64)", out SqlType? wide));

        Assert.Equal((ValueFamily.Text, 64), (narrow.Family, narrow.Length));
        Assert.Equal((narrow.Family, narrow.Length), (wide.Family, wide.Length));
        Assert.NotEqual<ParameterType>(narrow, wide);
    }

    // SQL Server's times are of the kind their values mean: a date and the
    // moments without an offset are moments, time a time of day, and
    // datetimeoffset a moment with an offset, which no PLC type is. Risk: a
    // date accepted into a time parameter, or a moment into a datetimeoffset
    // with an offset nobody chose, failing or shifted only when a run gets
    // there.
    [Theory]
    [InlineData("date", ValueFamily.Moment)]
    [InlineData("datetime", ValueFamily.Moment)]
    [InlineData("datetime2(3)", ValueFamily.Moment)]
    [InlineData("time(7)", ValueFamily.TimeOfDay)]
    [InlineData("datetimeoffset", ValueFamily.MomentWithOffset)]
    public void ATimeType_IsOfTheKindItsValuesMean(string sql, ValueFamily family)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        Assert.Equal(family, type.Family);
    }

    public static TheoryData<string, object, bool> WholeNumbers => new()
    {
        { "tinyint", (byte)0, true }, { "tinyint", (byte)255, true },
        { "tinyint", (short)0, true }, { "tinyint", (short)255, true }, { "tinyint", (short)256, false }, { "tinyint", (short)-1, false },
        { "tinyint", 0, true }, { "tinyint", 255, true }, { "tinyint", 256, false }, { "tinyint", -1, false },
        { "tinyint", 0L, true }, { "tinyint", 255L, true }, { "tinyint", 256L, false }, { "tinyint", -1L, false },
        { "tinyint", 0m, true }, { "tinyint", 255m, true }, { "tinyint", 256m, false }, { "tinyint", -1m, false },
        { "smallint", short.MinValue, true }, { "smallint", short.MaxValue, true },
        { "smallint", -32768, true }, { "smallint", 32767, true }, { "smallint", 32768, false }, { "smallint", -32769, false },
        { "smallint", -32768L, true }, { "smallint", 32767L, true }, { "smallint", 32768L, false }, { "smallint", -32769L, false },
        { "smallint", -32768m, true }, { "smallint", 32767m, true }, { "smallint", 32768m, false }, { "smallint", -32769m, false },
        { "int", int.MinValue, true }, { "int", int.MaxValue, true },
        { "int", 2147483647L, true }, { "int", 2147483648L, false }, { "int", -2147483648L, true }, { "int", -2147483649L, false },
        { "int", 2147483647m, true }, { "int", 2147483648m, false }, { "int", -2147483648m, true }, { "int", -2147483649m, false },
        { "bigint", long.MinValue, true }, { "bigint", long.MaxValue, true },
        { "bigint", 9223372036854775807m, true }, { "bigint", 9223372036854775808m, false },
        { "bigint", -9223372036854775808m, true }, { "bigint", -9223372036854775809m, false },
    };

    // A whole number is held by an integer type from its least value to its
    // largest, both included, whatever width it arrives in (a byte, a short,
    // an int, a long or a decimal, as ToDatabase hands it over), and not by
    // one past either end. Risk: a value at an end refused, so that a PLC's
    // full range does not fit a parameter that holds it, or one past it let
    // through to fail as an overflow in SqlClient on the line.
    [Theory]
    [MemberData(nameof(WholeNumbers))]
    public void AWholeNumber_IsHeldFromItsLeastToItsLargest_AndNotBeyond(string sql, object value, bool held)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));

        Assert.Equal(held, type.Holds(value));
    }

    // A real is held up to the largest single-precision float, in either
    // sign, whether it arrives as a float or as a double, and not past it, nor
    // when it is no number; a float parameter holds any finite one. Risk: the
    // largest float refused, or one past it let through to fail in SqlClient.
    [Fact]
    public void ARealNumber_IsHeldUpToTheLargestFloat_AndNotBeyond()
    {
        Assert.True(SqlType.TryParse("real", out SqlType? real));
        Assert.True(SqlType.TryParse("float", out SqlType? @float));

        Assert.True(real.Holds(float.MaxValue));
        Assert.True(real.Holds(-float.MaxValue));
        Assert.True(real.Holds((double)float.MaxValue));
        Assert.False(real.Holds(double.MaxValue));
        Assert.False(real.Holds(double.NaN));
        Assert.True(@float.Holds(double.MaxValue));
        Assert.False(@float.Holds(double.PositiveInfinity));
    }

    // Bytes are held up to the declared length, that length included, and
    // not past it. Risk: bytes cut in silence by SqlClient at the length, so
    // that a run stores less than the PLC sent.
    [Fact]
    public void Bytes_AreHeldUpToTheDeclaredLength()
    {
        Assert.True(SqlType.TryParse("varbinary(2)", out SqlType? type));

        Assert.True(type.Holds(new byte[2]));
        Assert.False(type.Holds(new byte[3]));
    }

    // A decimal holds the digits of its precision: its two ends are all nines
    // in the width it has, the least one negative, and with as many whole
    // digits as 28 (the most System.Decimal keeps) the largest whole number is
    // held and the next is not, while with more the ends are System.Decimal's
    // own. Risk: a decimal whose negative end is its positive one, so that a
    // range check passes a value the database then refuses, or whose
    // 28-digit edge is let through.
    [Fact]
    public void ADecimal_HoldsItsDigits_AndItsEndsAreAllNines()
    {
        Assert.True(SqlType.TryParse("decimal(10,2)", out SqlType? small));
        Assert.True(SqlType.TryParse("decimal(38,10)", out SqlType? edge));
        Assert.True(SqlType.TryParse("decimal(38,9)", out SqlType? beyond));

        Assert.Equal([-99999999.99m, 99999999.99m], small.Ends);
        Assert.Equal([-9999999999999999999999999999m, 9999999999999999999999999999m], edge.Ends);
        Assert.Equal([-decimal.MaxValue, decimal.MaxValue], beyond.Ends);
        Assert.True(edge.Holds(9999999999999999999999999999m));
        Assert.False(edge.Holds(10000000000000000000000000000m));
    }
}
