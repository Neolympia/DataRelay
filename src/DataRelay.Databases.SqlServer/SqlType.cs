using System.Data;
using System.Data.SqlTypes;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using DataRelay.Engine.Pieces;

namespace DataRelay.Databases.SqlServer;

// A stored procedure parameter's type as SQL Server states it -
// "int", "nvarchar(64)", "decimal(10,2)", "varbinary(max)" - which is how
// sys.parameters gives it and how a person copies it from the procedure.
// Length is null for "max" and for types that take no length.
public sealed partial record SqlType(SqlDbType DbType, int? Length, byte? Precision, byte? Scale)
    : ParameterType(FamilyOf(DbType), Length)
{
    private static readonly Dictionary<string, SqlDbType> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bit"] = SqlDbType.Bit,
        ["tinyint"] = SqlDbType.TinyInt,
        ["smallint"] = SqlDbType.SmallInt,
        ["int"] = SqlDbType.Int,
        ["bigint"] = SqlDbType.BigInt,
        ["real"] = SqlDbType.Real,
        ["float"] = SqlDbType.Float,
        ["decimal"] = SqlDbType.Decimal,
        ["numeric"] = SqlDbType.Decimal,
        ["char"] = SqlDbType.Char,
        ["varchar"] = SqlDbType.VarChar,
        ["nchar"] = SqlDbType.NChar,
        ["nvarchar"] = SqlDbType.NVarChar,
        ["binary"] = SqlDbType.Binary,
        ["varbinary"] = SqlDbType.VarBinary,
        ["date"] = SqlDbType.Date,
        ["time"] = SqlDbType.Time,
        ["datetime"] = SqlDbType.DateTime,
        ["datetime2"] = SqlDbType.DateTime2,
        ["datetimeoffset"] = SqlDbType.DateTimeOffset
    };

    // Every name a parameter's type may be written with.
    internal static IEnumerable<string> Written => ByName.Keys;

    // What the values are, the form of a datum an output fills; a decimal
    // keeps its digits, so it reaches a whole-number tag, a packet or
    // another decimal as it left the procedure.
    public override ValueForm Form => DbType switch
    {
        SqlDbType.Bit => ValueForm.Bit,
        SqlDbType.TinyInt => ValueForm.UInt8,
        SqlDbType.SmallInt => ValueForm.Int16,
        SqlDbType.Int => ValueForm.Int32,
        SqlDbType.BigInt => ValueForm.Int64,
        SqlDbType.Real => ValueForm.Single,
        SqlDbType.Float => ValueForm.Double,
        SqlDbType.Decimal => ValueForm.Decimal,
        SqlDbType.Char or SqlDbType.VarChar or SqlDbType.NChar or SqlDbType.NVarChar => ValueForm.Text,
        SqlDbType.Binary or SqlDbType.VarBinary => ValueForm.UInt8,
        SqlDbType.Date => ValueForm.Date,
        SqlDbType.Time => ValueForm.TimeOfDay,
        SqlDbType.DateTimeOffset => ValueForm.MomentWithOffset,
        SqlDbType.DateTime or SqlDbType.DateTime2 => ValueForm.Moment,
        _ => throw new UnreachableException($"{DbType} is no type a parameter is read as.")
    };

    // SQL Server has no unsigned integers nor a signed byte, so each goes up
    // one width on the way in, and a character travels as text; a bit going
    // into a number becomes 0 or 1. On the way back the engine checks that
    // every value fits the tag it goes to.
    public override object? ToDatabase(object? value)
    {
        object? sql = value switch
        {
            sbyte number => (short)number,
            ushort number => (int)number,
            uint number => (long)number,
            ulong number => (decimal)number,
            char letter => letter.ToString(),
            _ => value
        };

        return Family is ValueFamily.WholeNumber or ValueFamily.RealNumber && sql is bool flag ? (flag ? 1 : 0) : sql;
    }

    // Dates and binary values have no literal form yet: their textual format
    // is a contract not settled, as for PLC literals. A value the parameter
    // does not hold is no value of it.
    public override object? Literal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        object? read = Family switch
        {
            ValueFamily.Logical => bool.TryParse(text, out bool flag) ? flag : text is "0" or "1" ? text == "1" : null,
            ValueFamily.WholeNumber => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole) ? whole : null,
            ValueFamily.RealNumber => decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number) ? number : null,
            ValueFamily.Text => text,
            _ => null
        };

        return read is not null && Holds(read) ? read : null;
    }

    // SqlClient fails on a number past its type's range or a decimal's
    // digits, and on a float that is not finite; it cuts a text or bytes
    // longer than the size in silence. A text is measured in characters, as
    // SqlClient sends it: a varchar's bytes in its collation are the
    // server's. The other types hold whatever a PLC's value becomes. The
    // cutting, and what a decimal's digits past its scale become, are not
    // yet confirmed on a SQL Server.
    public override bool Holds(object value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return DbType switch
        {
            SqlDbType.TinyInt => Within(value, byte.MinValue, byte.MaxValue),
            SqlDbType.SmallInt => Within(value, short.MinValue, short.MaxValue),
            SqlDbType.Int => Within(value, int.MinValue, int.MaxValue),
            SqlDbType.BigInt => Within(value, long.MinValue, long.MaxValue),
            SqlDbType.Real => Real(value) is { } real && double.IsFinite(real) && Math.Abs(real) <= float.MaxValue,
            SqlDbType.Float => Real(value) is { } real && double.IsFinite(real),
            SqlDbType.Decimal => HasRoomFor(value),
            SqlDbType.Char or SqlDbType.VarChar or SqlDbType.NChar or SqlDbType.NVarChar => value is not string text || text.Length <= (Length ?? int.MaxValue),
            SqlDbType.Binary or SqlDbType.VarBinary => value is not byte[] bytes || bytes.Length <= (Length ?? int.MaxValue),
            SqlDbType.DateTime => value is not DateTime moment || (moment >= SqlDateTime.MinValue.Value && moment <= SqlDateTime.MaxValue.Value),
            _ => true
        };
    }

    public static bool TryParse(string? text, [NotNullWhen(true)] out SqlType? type)
    {
        type = null;
        Match match = Shape().Match(text?.Trim() ?? string.Empty);
        if (!match.Success || !ByName.TryGetValue(match.Groups["name"].Value, out SqlDbType dbType))
        {
            return false;
        }

        string first = match.Groups["first"].Value;
        string second = match.Groups["second"].Value;
        bool sized = dbType is SqlDbType.Char or SqlDbType.VarChar or SqlDbType.NChar or SqlDbType.NVarChar or SqlDbType.Binary or SqlDbType.VarBinary;

        if (dbType == SqlDbType.Decimal)
        {
            // Read as whole numbers and checked before narrowing, so a
            // precision of 300 is a type that is not one, not an overflow.
            int precision = first.Length == 0 ? 18 : Number(first);
            int scale = second.Length == 0 ? 0 : Number(second);
            if (precision is < 1 or > 38 || scale < 0 || scale > precision)
            {
                return false;
            }

            type = new SqlType(dbType, null, (byte)precision, (byte)scale);
            return true;
        }

        if (second.Length > 0 || (!sized && first.Length > 0 && dbType is not (SqlDbType.Time or SqlDbType.DateTime2 or SqlDbType.DateTimeOffset or SqlDbType.Float)))
        {
            return false;
        }

        int? size = null;
        if (sized)
        {
            if (first.Equals("max", StringComparison.OrdinalIgnoreCase))
            {
                size = null;
            }
            else if (first.Length == 0)
            {
                // SQL Server's own default when a length is left out.
                size = 1;
            }
            else if (!int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length < 1 || length > 8000)
            {
                return false;
            }
            else
            {
                size = length;
            }
        }

        type = new SqlType(dbType, size, null, null);
        return true;
    }

    private static ValueFamily FamilyOf(SqlDbType type) => type switch
    {
        SqlDbType.Bit => ValueFamily.Logical,
        SqlDbType.TinyInt or SqlDbType.SmallInt or SqlDbType.Int or SqlDbType.BigInt => ValueFamily.WholeNumber,
        SqlDbType.Real or SqlDbType.Float or SqlDbType.Decimal => ValueFamily.RealNumber,
        SqlDbType.Char or SqlDbType.VarChar or SqlDbType.NChar or SqlDbType.NVarChar => ValueFamily.Text,
        SqlDbType.Binary or SqlDbType.VarBinary => ValueFamily.Binary,
        SqlDbType.Time => ValueFamily.TimeOfDay,
        SqlDbType.DateTimeOffset => ValueFamily.MomentWithOffset,
        SqlDbType.Date or SqlDbType.DateTime or SqlDbType.DateTime2 => ValueFamily.Moment,
        _ => throw new UnreachableException($"{type} is no type a parameter is read as.")
    };

    // In the CLR type of Form; a decimal's ends are its largest number as
    // System.Decimal holds it.
    public override IReadOnlyList<object> Ends => DbType switch
    {
        SqlDbType.Bit => [false, true],
        SqlDbType.TinyInt => [byte.MinValue, byte.MaxValue],
        SqlDbType.SmallInt => [short.MinValue, short.MaxValue],
        SqlDbType.Int => [int.MinValue, int.MaxValue],
        SqlDbType.BigInt => [long.MinValue, long.MaxValue],
        SqlDbType.Real => [float.MinValue, float.MaxValue],
        SqlDbType.Float => [double.MinValue, double.MaxValue],
        SqlDbType.Decimal => [-LargestDecimal, LargestDecimal],
        SqlDbType.Char or SqlDbType.VarChar or SqlDbType.NChar or SqlDbType.NVarChar or SqlDbType.Binary or SqlDbType.VarBinary => [],
        SqlDbType.Time => [uint.MinValue, DayMilliseconds.Last],
        SqlDbType.DateTime => [SqlDateTime.MinValue.Value, SqlDateTime.MaxValue.Value],
        SqlDbType.Date or SqlDbType.DateTime2 => [DateTime.MinValue, DateTime.MaxValue],
        SqlDbType.DateTimeOffset => [DateTimeOffset.MinValue, DateTimeOffset.MaxValue],
        _ => throw new UnreachableException($"{DbType} is no type a parameter is read as.")
    };

    // All nines: as many whole digits as the precision leaves past the scale,
    // and as many fractional ones as System.Decimal's 28 digits leave beside
    // them, so the end is never rounded up past what the type holds. With
    // more than 28 whole digits the end is System.Decimal's own: an output
    // past it is refused when it is read (SqlOutput).
    private decimal LargestDecimal
    {
        get
        {
            int whole = (Precision ?? 18) - (Scale ?? 0);
            if (whole > 28)
            {
                return decimal.MaxValue;
            }

            int fraction = Math.Min(Scale ?? 0, 28 - whole);
            return Power(whole) - (1m / Power(fraction));
        }
    }

    private static decimal Power(int exponent)
    {
        decimal result = 1;
        for (int i = 0; i < exponent; i++)
        {
            result *= 10;
        }

        return result;
    }

    // A whole number as ToDatabase hands it, a bit already 0 or 1.
    private static bool Within(object value, decimal least, decimal most) => value switch
    {
        byte number => number >= least && number <= most,
        short number => number >= least && number <= most,
        int number => number >= least && number <= most,
        long number => number >= least && number <= most,
        decimal number => number >= least && number <= most,
        _ => false
    };

    private static double? Real(object value) => value switch
    {
        float number => number,
        double number => number,
        decimal number => (double)number,
        byte or short or int or long => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        _ => null
    };

    // A decimal holds fewer whole digits than its precision by its scale;
    // the digits past the scale are fitted to it by SqlClient, never refused
    // (not yet confirmed on a SQL Server for a value rounded up a digit).
    // .NET's decimal, which SqlClient converts a float into, ends near 7.9e28.
    private bool HasRoomFor(object value)
    {
        int digits = (Precision ?? 18) - (Scale ?? 0);
        if (value is float or double)
        {
            double real = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return double.IsFinite(real) && Math.Abs(Math.Truncate(real)) < Math.Min(Math.Pow(10, digits), (double)decimal.MaxValue);
        }

        decimal? number = value switch
        {
            byte or short or int or long or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
            _ => null
        };
        if (number is not { } whole)
        {
            return false;
        }

        return digits > 28 || Math.Abs(decimal.Truncate(whole)) < Power(digits);
    }

    // Digits only, as the pattern allows; anything past what an int holds is
    // out of every range above anyway.
    private static int Number(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : int.MaxValue;

    [GeneratedRegex(@"^(?<name>[a-z0-9]+)\s*(\(\s*(?<first>max|\d+)\s*(,\s*(?<second>\d+)\s*)?\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Shape();
}
