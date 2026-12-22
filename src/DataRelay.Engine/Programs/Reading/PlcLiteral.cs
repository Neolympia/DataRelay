using System.Globalization;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// A value written in a block for a PLC type, in the CLR type the type is held
// in, and only one the type admits. Dates and times are deliberately
// missing: their textual format is a contract not settled yet, and inventing
// one here would bake a guess into every configuration file written from now
// on. Arrays have no literal form a person would type into a block, so they
// are left out too.
internal static class PlcLiteral
{
    public static bool Supported(PlcType type) =>
        type.Family is ValueFamily.Logical or ValueFamily.WholeNumber or ValueFamily.RealNumber or ValueFamily.Text;

    // The value, or null when the text is none of the type.
    public static object? Of(PlcType type, string text)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(text);

        return Supported(type) && Convert(type.Form, text) is { } value && type.Admits(value) ? value : null;
    }

    // The value, or null with the reason in errors.
    public static object? Parse(PlcType type, string text, string path, List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!Supported(type))
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.LiteralTypeUnsupported,
                $"Literal values of type {type} are not supported yet.",
                new Dictionary<string, object> { ["type"] = type.Name }));
            return null;
        }

        if (Of(type, text) is not { } value)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.LiteralInvalid,
                $"'{text}' is not a valid {type} value.",
                new Dictionary<string, object> { ["text"] = text, ["type"] = type.Name }));
            return null;
        }

        return value;
    }

    private static object? Convert(ValueForm form, string text)
    {
        const NumberStyles Integer = NumberStyles.Integer;
        const NumberStyles Real = NumberStyles.Float;
        CultureInfo invariant = CultureInfo.InvariantCulture;

        return form switch
        {
            ValueForm.Bit => bool.TryParse(text, out bool flag) ? flag : null,
            ValueForm.Int8 => sbyte.TryParse(text, Integer, invariant, out sbyte i8) ? i8 : null,
            ValueForm.UInt8 => byte.TryParse(text, Integer, invariant, out byte u8) ? u8 : null,
            ValueForm.Int16 => short.TryParse(text, Integer, invariant, out short i16) ? i16 : null,
            ValueForm.UInt16 => ushort.TryParse(text, Integer, invariant, out ushort u16) ? u16 : null,
            ValueForm.Int32 => int.TryParse(text, Integer, invariant, out int i32) ? i32 : null,
            ValueForm.UInt32 => uint.TryParse(text, Integer, invariant, out uint u32) ? u32 : null,
            ValueForm.Int64 => long.TryParse(text, Integer, invariant, out long i64) ? i64 : null,
            ValueForm.UInt64 => ulong.TryParse(text, Integer, invariant, out ulong u64) ? u64 : null,

            // Finite only: past its range a number reads as infinity, and
            // "NaN" or "Infinity" read as themselves, which in a station file
            // are slips rather than values anybody means.
            ValueForm.Single => float.TryParse(text, Real, invariant, out float f32) && float.IsFinite(f32) ? f32 : null,
            ValueForm.Double => double.TryParse(text, Real, invariant, out double f64) && double.IsFinite(f64) ? f64 : null,
            ValueForm.Decimal => decimal.TryParse(text, Real, invariant, out decimal exact) ? exact : null,

            ValueForm.Character => text.Length == 1 ? text[0] : null,
            ValueForm.Text => text,
            _ => null
        };
    }
}
