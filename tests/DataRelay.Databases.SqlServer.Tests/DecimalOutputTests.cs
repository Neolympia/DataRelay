using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

// A decimal output keeps its decimal digits from the procedure to wherever
// its datum goes, asked of the real SQL Server types and the real
// controller's.
public sealed class DecimalOutputTests
{
    // A decimal output's datum holds the very number the procedure returned:
    // into a whole-number tag, into a packet and into a parameter of its own
    // type it arrives with every digit, as for a ULInt's largest value
    // through a decimal(20,0). Risk: a number past 15 significant digits
    // rounded on the way, and a PLC or a second procedure handed a number
    // the first never returned.
    [Theory]
    [InlineData("decimal(20,0)", "18446744073709551615")]
    [InlineData("decimal(18,0)", "123456789012345678")]
    [InlineData("decimal(18,2)", "-1234567890123456.78")]
    [InlineData("numeric(28,0)", "9999999999999999999999999999")]
    public void ADecimalOutput_KeepsEveryDigit(string sql, string returned)
    {
        Assert.True(SqlType.TryParse(sql, out SqlType? type));
        decimal number = decimal.Parse(returned, CultureInfo.InvariantCulture);

        object held = PlcConvert.ToPlc(number, DataTypes.OutputShape(type, sql, mostArrayElements: null), "'Out'", intoTag: false);
        string packet = PacketJson.Write([new PacketValue("Out", new OutputType(sql, type), held)]);
        object? sent = type.ToDatabase(held);

        Assert.Equal(number, Assert.IsType<decimal>(held));
        Assert.Equal($$"""{"Out":{{returned}}}""", packet);
        Assert.Equal(number, sent);
        Assert.True(type.Holds(sent!));
    }

    // A whole decimal output reaches a whole-number tag exactly, even past
    // the 2^53 a double counts to without a gap. Risk: a counter or an
    // identifier written to the PLC off by a few units.
    [Fact]
    public void AWholeDecimalOutput_ReachesAULIntTagExactly()
    {
        Assert.True(SqlType.TryParse("decimal(20,0)", out SqlType? type));
        object held = PlcConvert.ToPlc(18_446_744_073_709_551_615m, DataTypes.OutputShape(type, "decimal(20,0)", mostArrayElements: null), "'Out'", intoTag: false);

        object written = PlcConvert.ToPlc(held, new DatumShape(TestTypes.Huge, null), "'Out'", intoTag: true);

        Assert.Equal(ulong.MaxValue, Assert.IsType<ulong>(written));
    }

    // A decimal returned by SQL Server is read as a System.Decimal when it
    // holds one; digits past the 28 or 29 it keeps are fractional ones and
    // are rounded off, as a decimal going in is fitted to its scale; a whole
    // part past System.Decimal's range stops the run as not convertible,
    // naming the parameter. Risk: SqlClient's own overflow ending the run as
    // an unexpected failure, or a number cut to a different one.
    [Theory]
    [InlineData("12345.678", "12345.678")]
    [InlineData("0.12345678901234567890123456789012345678", "0.1234567890123456789012345679")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
    public void ADecimalFromSqlServer_IsReadAsSystemDecimalHoldsIt(string returned, string read)
    {
        decimal number = SqlOutput.Decimal(SqlDecimal.Parse(returned), "@Out");

        Assert.Equal(decimal.Parse(read, CultureInfo.InvariantCulture), number);
    }

    // A decimal returned by SQL Server whose whole part is past
    // System.Decimal's range, about 7.9e28, stops the run as not
    // convertible, naming the parameter. Risk: SqlClient's own overflow
    // ending the run as an unexpected failure, or the number cut to another.
    [Fact]
    public void ADecimalFromSqlServer_PastSystemDecimal_IsNotConvertible()
    {
        TransactionException ex = Assert.Throws<TransactionException>(() =>
            SqlOutput.Decimal(SqlDecimal.Parse("1000000000000000000000000000000"), "@Out"));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
        Assert.Contains("@Out", ex.Error.Detail, StringComparison.Ordinal);
    }

    // An output parameter's value is null when SQL Server returned NULL and
    // the value as it is otherwise: an int as the int, a decimal as the
    // System.Decimal it holds, a decimal that is NULL as null. Risk: a NULL
    // handed to the PLC or to the next procedure as DBNull or as zero, or a
    // value lost on its way out of the parameter.
    [Fact]
    public void AnOutputsValue_IsNullForNullAndTheValueOtherwise()
    {
        Assert.Null(SqlOutput.Value(new SqlParameter("@Out", SqlDbType.Int) { Value = DBNull.Value }));
        Assert.Equal(5, SqlOutput.Value(new SqlParameter("@Out", SqlDbType.Int) { Value = 5 }));
        Assert.Null(SqlOutput.Value(new SqlParameter("@Out", SqlDbType.Decimal) { Value = SqlDecimal.Null }));
        Assert.Equal(12.5m, SqlOutput.Value(new SqlParameter("@Out", SqlDbType.Decimal) { Value = new SqlDecimal(12.5m) }));
    }
}
