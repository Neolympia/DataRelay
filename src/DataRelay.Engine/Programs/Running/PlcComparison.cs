using DataRelay.Engine.Diagnostics;

namespace DataRelay.Engine.Programs.Running;

// Orders a value the PLC delivered against one the configuration holds.
// Both already carry the CLR type the tag's PLC type maps to, so a mismatch
// means the PLC answered with another width than was declared - an Int32
// where an Int16 was promised - and that is an error, not a false.
internal static class PlcComparison
{
    public static int Compare(object? current, object? comparison)
    {
        if (current is not IComparable comparable || comparison is null)
        {
            throw new TransactionException(new TransactionError(
                ErrorCode.TriggerValueIncomparable,
                $"Cannot compare value '{current ?? "null"}' with '{comparison ?? "null"}'."));
        }

        try
        {
            return comparable.CompareTo(comparison);
        }
        catch (ArgumentException ex)
        {
            throw new TransactionException(new TransactionError(
                ErrorCode.TriggerValueIncomparable,
                $"The value is a {current.GetType().Name}, the one it is compared with a {comparison.GetType().Name}."), ex);
        }
    }
}
