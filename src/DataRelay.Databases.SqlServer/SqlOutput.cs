using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using DataRelay.Engine.Diagnostics;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

// An output parameter's value once the call returns, in the CLR type of its
// form, null for NULL. A decimal is read as SQL Server's own SqlDecimal:
// SqlClient's Value overflows on one System.Decimal cannot hold, which
// would end the run as an unexpected failure.
internal static class SqlOutput
{
    public static object? Value(SqlParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        if (parameter.SqlDbType == SqlDbType.Decimal)
        {
            return parameter.SqlValue is SqlDecimal { IsNull: false } number ? Decimal(number, parameter.ParameterName) : null;
        }

        return parameter.Value is DBNull ? null : parameter.Value;
    }

    // A decimal of up to 38 digits as System.Decimal holds it. Digits past
    // the 28 or 29 it keeps are fractional ones, rounded off as SqlClient
    // fits a decimal going in to its scale; a whole part past its range is
    // no number DataRelay can carry, and stops the run.
    internal static decimal Decimal(SqlDecimal number, string parameter)
    {
        try
        {
            return number.Value;
        }
        catch (OverflowException)
        {
        }

        try
        {
            return decimal.Parse(number.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture);
        }
        catch (OverflowException ex)
        {
            throw new TransactionException(
                new TransactionError(ErrorCode.ValueNotConvertible, $"{parameter} holds {number}, past the largest decimal DataRelay carries (about 7.9e28)."),
                ex);
        }
    }
}
