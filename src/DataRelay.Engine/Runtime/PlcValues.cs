using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Runtime;

// The error code in the answer to the PLC, widened to whatever integer type
// the PLC declared for it.
internal static class PlcValues
{
    // Only the integer widths the validator allows for ErrorCode.
    public static object ToIntegerTag(int value, PlcType type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return type.Form switch
        {
            ValueForm.Int32 => value,
            ValueForm.UInt32 => (uint)value,
            ValueForm.Int64 => (long)value,
            ValueForm.UInt64 => (ulong)value,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a 32-bit or wider integer type.")
        };
    }
}
