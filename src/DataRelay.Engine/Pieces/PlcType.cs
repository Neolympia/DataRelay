using System.Diagnostics;

namespace DataRelay.Engine.Pieces;

// A PLC data type as its controller declares it, in the terms the rest of
// the engine works with: the form of its values and which of them it
// admits. The controller derives it to keep what is its own beside it; the
// engine reads only what is here, so it never names a controller's type.
public abstract record PlcType
{
    protected PlcType(string name, ValueForm form)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        Form = form;
        Family = FamilyOf(form);
        HeldIn = HeldInOf(form);
    }

    // As a station file writes it and the controller's own tools show it.
    public string Name { get; }

    public ValueForm Form { get; }

    public ValueFamily Family { get; }

    // The CLR type a value of the type is held in, the same wherever it
    // travels: converted for the PLC, read from it, or written into it.
    public Type HeldIn { get; }

    // A text's size is not implied by its type: a tag declares it, as the
    // PLC does, up to LongestText when the controller sets a ceiling.
    public bool TakesLength => Form == ValueForm.Text;

    public int? LongestText { get; init; }

    // The highest character a character or a text of the type holds.
    public char LastCharacter { get; init; } = char.MaxValue;

    // The first and the last moment a date or a moment of the type holds.
    public DateTime Earliest { get; init; } = DateTime.MinValue;

    public DateTime Latest { get; init; } = DateTime.MaxValue;

    // An array of the type is one binary value, as a database holds bytes,
    // rather than a list of values.
    public bool ArrayIsBinary { get; init; }

    public bool IsNumber => Family is ValueFamily.WholeNumber or ValueFamily.RealNumber;

    // Wide enough for an error code: the numbering runs in blocks of ten
    // thousand per origin, which 16 bits cannot hold.
    public bool HoldsErrorCode => Form is ValueForm.Int32 or ValueForm.UInt32 or ValueForm.Int64 or ValueForm.UInt64;

    // Whether a value already held in HeldIn is one the type holds: every
    // one is, but a character or a text past LastCharacter and a date or a
    // moment outside Earliest and Latest.
    public bool Admits(object value) => value switch
    {
        char letter => letter <= LastCharacter,
        string text => !text.AsSpan().ContainsAnyExceptInRange(char.MinValue, LastCharacter),
        DateTime moment => moment >= Earliest && moment <= Latest,
        _ => true
    };

    // Messages name the type as a person writes it.
    public sealed override string ToString() => Name;

    // Every form is named, so a new one is a choice to make here rather
    // than one taken in silence.
    private static ValueFamily FamilyOf(ValueForm form) => form switch
    {
        ValueForm.Bit => ValueFamily.Logical,
        ValueForm.Single or ValueForm.Double or ValueForm.Decimal => ValueFamily.RealNumber,
        ValueForm.Character or ValueForm.Text => ValueFamily.Text,
        ValueForm.Date or ValueForm.Moment => ValueFamily.Moment,
        ValueForm.TimeOfDay => ValueFamily.TimeOfDay,
        ValueForm.Duration => ValueFamily.Duration,
        ValueForm.MomentWithOffset => ValueFamily.MomentWithOffset,
        ValueForm.Int8 or ValueForm.UInt8 or ValueForm.Int16 or ValueForm.UInt16
            or ValueForm.Int32 or ValueForm.UInt32 or ValueForm.Int64 or ValueForm.UInt64 => ValueFamily.WholeNumber,
        _ => throw new UnreachableException($"The form {form} has no family.")
    };

    private static Type HeldInOf(ValueForm form) => form switch
    {
        ValueForm.Bit => typeof(bool),
        ValueForm.Int8 => typeof(sbyte),
        ValueForm.UInt8 => typeof(byte),
        ValueForm.Int16 => typeof(short),
        ValueForm.UInt16 => typeof(ushort),
        ValueForm.Int32 or ValueForm.Duration => typeof(int),
        ValueForm.UInt32 or ValueForm.TimeOfDay => typeof(uint),
        ValueForm.Int64 => typeof(long),
        ValueForm.UInt64 => typeof(ulong),
        ValueForm.Single => typeof(float),
        ValueForm.Double => typeof(double),
        ValueForm.Decimal => typeof(decimal),
        ValueForm.Character => typeof(char),
        ValueForm.Text => typeof(string),
        ValueForm.MomentWithOffset => typeof(DateTimeOffset),
        ValueForm.Date or ValueForm.Moment => typeof(DateTime),
        _ => throw new UnreachableException($"The form {form} is held in no type.")
    };
}
