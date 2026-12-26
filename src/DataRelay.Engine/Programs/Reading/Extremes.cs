using System.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Reading;

// The values farthest apart a datum of a shape may hold, as a run would send
// them to a parameter: if the parameter holds both ends, it holds every value
// between. Only the database's provider knows what its types hold, and what
// an output of one gives back; the engine asks it, and so never names one.
// A text or bytes is only as long as the parameter needs to decide: one
// past its size, which an array of a protocol not known could otherwise
// make gigabytes.
internal static class Extremes
{
    // Whether some value of the datum is one the parameter does not hold.
    public static bool MayNotFit(ParameterType parameter, DatumShape shape)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        return Of(shape, parameter)
            .Select(value => parameter.ToDatabase(PlcConvert.ForDatabase(value, shape.Type)))
            .Any(value => value is not null && !parameter.Holds(value));
    }

    // A text one past what the parameter holds, or as long as a text gets when
    // it has no size: a datum without a limit, such as a packet, may be longer
    // than whatever a sized parameter holds.
    public static string Unbounded(ParameterType parameter) => new('x', Decisive(int.MaxValue, parameter));

    // A length, cut to one past the parameter's size, or to nothing when it
    // has none and holds any. A draft with no protocol known may name a
    // length below zero, which nothing refuses until its protocol is known.
    private static int Decisive(int length, ParameterType parameter) =>
        parameter.Length is { } size ? Math.Clamp(length, 0, size + 1) : 0;

    private static IEnumerable<object> Of(DatumShape shape, ParameterType parameter)
    {
        if (shape.Elements is { } elements)
        {
            return [new byte[Decisive(elements, parameter)]];
        }

        PlcType type = shape.Type;
        if (type is OutputType { Parameter.Ends: { Count: > 0 } ends })
        {
            return ends;
        }

        return type.Form switch
        {
            ValueForm.Bit => [false, true],
            ValueForm.Int8 => [sbyte.MinValue, sbyte.MaxValue],
            ValueForm.UInt8 => [byte.MinValue, byte.MaxValue],
            ValueForm.Int16 => [short.MinValue, short.MaxValue],
            ValueForm.UInt16 => [ushort.MinValue, ushort.MaxValue],
            ValueForm.Int32 or ValueForm.Duration => [int.MinValue, int.MaxValue],
            ValueForm.UInt32 => [uint.MinValue, uint.MaxValue],
            ValueForm.Int64 => [long.MinValue, long.MaxValue],
            ValueForm.UInt64 => [ulong.MinValue, ulong.MaxValue],
            ValueForm.Single => [float.MinValue, float.MaxValue],
            ValueForm.Double => [double.MinValue, double.MaxValue],
            ValueForm.Decimal => [decimal.MinValue, decimal.MaxValue],
            ValueForm.Character => [type.LastCharacter],
            ValueForm.Text => [new string('x', Decisive(shape.MaxLength ?? int.MaxValue, parameter))],
            ValueForm.Date or ValueForm.Moment => [type.Earliest, type.Latest],
            ValueForm.TimeOfDay => [uint.MinValue, DayMilliseconds.Last],
            ValueForm.MomentWithOffset => [DateTimeOffset.MinValue, DateTimeOffset.MaxValue],
            _ => throw new UnreachableException($"The form {type.Form} has no extremes.")
        };
    }
}
