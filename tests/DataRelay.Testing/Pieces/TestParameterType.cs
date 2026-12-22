using System.Globalization;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A parameter type of the test provider: a family, a length for text and
// bytes, and for a whole number the largest it holds either way (null for
// any). A value goes into it as it is, and a literal reads as the family
// reads it, so what a test sees is the engine's work and not a database's.
public sealed record TestParameterType(ValueFamily Family, int? Length, long? Largest = null) : ParameterType(Family, Length)
{
    public override ValueForm Form => Family switch
    {
        ValueFamily.Logical => ValueForm.Bit,
        ValueFamily.WholeNumber => Largest is null ? ValueForm.Int64 : ValueForm.Int16,
        ValueFamily.RealNumber => ValueForm.Double,
        ValueFamily.Text => ValueForm.Text,
        ValueFamily.Binary => ValueForm.UInt8,
        ValueFamily.TimeOfDay => ValueForm.TimeOfDay,
        ValueFamily.Duration => ValueForm.Duration,
        ValueFamily.MomentWithOffset => ValueForm.MomentWithOffset,
        ValueFamily.Moment => ValueForm.Moment,
        _ => throw new ArgumentOutOfRangeException(nameof(Family), Family, "No test type is of this family.")
    };

    public override object? ToDatabase(object? value) => value;

    public override object? Literal(string text)
    {
        object? read = Family switch
        {
            ValueFamily.Logical => bool.TryParse(text, out bool flag) ? flag : null,
            ValueFamily.WholeNumber => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole) ? whole : null,
            ValueFamily.RealNumber => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) ? real : null,
            ValueFamily.Text => text,
            _ => null
        };

        return read is not null && Holds(read) ? read : null;
    }

    public override bool Holds(object value) => value switch
    {
        string text => text.Length <= (Length ?? int.MaxValue),
        byte[] bytes => bytes.Length <= (Length ?? int.MaxValue),
        _ when Largest is { } largest && Family == ValueFamily.WholeNumber => Convert.ToDecimal(value, CultureInfo.InvariantCulture) is var number && Math.Abs(number) <= largest,
        _ => true
    };

    public override IReadOnlyList<object> Ends => Family switch
    {
        ValueFamily.Logical => [false, true],
        ValueFamily.WholeNumber => Largest is { } largest ? [(short)-largest, (short)largest] : [long.MinValue, long.MaxValue],
        ValueFamily.RealNumber => [double.MinValue, double.MaxValue],
        ValueFamily.TimeOfDay => [uint.MinValue, 86_399_999u],
        ValueFamily.Duration => [int.MinValue, int.MaxValue],
        ValueFamily.Moment => [DateTime.MinValue, DateTime.MaxValue],
        ValueFamily.MomentWithOffset => [DateTimeOffset.MinValue, DateTimeOffset.MaxValue],
        _ => []
    };
}
