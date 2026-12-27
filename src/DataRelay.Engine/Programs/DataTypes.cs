using System.Diagnostics;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// Which values may flow where. The rules are deliberately about kinds of
// value rather than exact types: a 32-bit whole number read from the PLC may
// go into a parameter of 32 or 64 bits, and a whole number into a real one,
// but text never becomes a number and a bit never becomes a date. Whether a
// value fits the narrower of two types of the same kind is checked when it
// moves, at run time, where the value itself is known.
public static class DataTypes
{
    // An array of a type whose arrays are binary is one binary value, as a
    // database holds bytes; an array of anything else is a list of values,
    // which only a packet carries.
    public static DataKind KindOf(PlcType type, int? elements)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (elements is null)
        {
            return new DataKind(type.Family, IsArray: false);
        }

        return type.ArrayIsBinary
            ? new DataKind(ValueFamily.Binary, IsArray: false)
            : new DataKind(type.Family, IsArray: true);
    }

    public static bool Fits(DataKind from, DataKind to) => from.IsArray == to.IsArray && Fits(from.Family, to.Family);

    public static string Describe(DataKind kind) => kind.IsArray ? $"an array of {Describe(kind.Family)}" : Describe(kind.Family);

    // A value of one kind can go where another is expected when nothing is
    // lost in kind: a whole number into a real one, a bit into a number, a
    // duration into the whole number of milliseconds it counts and back. A
    // moment with an offset goes nowhere else: which offset a PLC's clock
    // keeps is the plant's to know, so the procedure converts it.
    public static bool Fits(ValueFamily from, ValueFamily to)
    {
        return from == to
            || (from == ValueFamily.WholeNumber && to is ValueFamily.RealNumber or ValueFamily.Duration)
            || (from == ValueFamily.Duration && to == ValueFamily.WholeNumber)
            || (from == ValueFamily.Logical && to == ValueFamily.WholeNumber);
    }

    // The shape an output takes when it becomes a new datum rather than
    // filling a variable: the parameter's own (OutputType), named as written,
    // but never at any length, since every message about the datum names it.
    // Text is as long as declared, or of any length; bytes become an array of
    // the size declared, within the longest array the station's protocol
    // carries, or of that longest; of any size while no protocol is known.
    public static DatumShape OutputShape(ParameterType type, string written, int? mostArrayElements)
    {
        ArgumentNullException.ThrowIfNull(type);

        var output = new OutputType(ForeignText.Abridged(written), type);
        int most = mostArrayElements ?? int.MaxValue;
        return type.Family switch
        {
            ValueFamily.Text => new(output, type.Length),
            ValueFamily.Binary => new(output, null, Math.Min(type.Length ?? most, most)),
            _ => new(output, null)
        };
    }

    // The kind of value in words, for messages a person reads.
    public static string Describe(ValueFamily family) => family switch
    {
        ValueFamily.Logical => "a true or false value",
        ValueFamily.WholeNumber => "a whole number",
        ValueFamily.RealNumber => "a real number",
        ValueFamily.Text => "text",
        ValueFamily.Binary => "bytes",
        ValueFamily.Moment => "a date or a date and time",
        ValueFamily.TimeOfDay => "a time of day",
        ValueFamily.Duration => "a duration",
        ValueFamily.MomentWithOffset => "a date and time with a UTC offset",
        _ => throw new UnreachableException($"No words for {family}.")
    };
}
