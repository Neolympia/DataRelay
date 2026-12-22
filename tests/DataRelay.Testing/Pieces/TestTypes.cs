using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Testing;

// The types of the test controller, named as no PLC names its own: a test
// that passes with them shows the engine read the type the controller gave
// and never a name it knows. A Note holds 100 characters of ASCII, a Day
// runs over the 2000s.
public sealed class TestTypes : IPlcTypes
{
    public const string TypeUnknown = "config.plcType.testUnknown";

    public static readonly TestTypes Instance = new();

    public static readonly PlcType Flag = new TestType("Flag", ValueForm.Bit);
    public static readonly PlcType Tiny = new TestType("Tiny", ValueForm.Int8);
    public static readonly PlcType Octet = new TestType("Octet", ValueForm.UInt8) { ArrayIsBinary = true };
    public static readonly PlcType Level = new TestType("Level", ValueForm.UInt8);
    public static readonly PlcType Small = new TestType("Small", ValueForm.Int16);
    public static readonly PlcType Half = new TestType("Half", ValueForm.UInt16);
    public static readonly PlcType Count = new TestType("Count", ValueForm.Int32);
    public static readonly PlcType Tally = new TestType("Tally", ValueForm.UInt32);
    public static readonly PlcType Large = new TestType("Large", ValueForm.Int64);
    public static readonly PlcType Huge = new TestType("Huge", ValueForm.UInt64);
    public static readonly PlcType Ratio = new TestType("Ratio", ValueForm.Single);
    public static readonly PlcType Measure = new TestType("Measure", ValueForm.Double);
    public static readonly PlcType Letter = new TestType("Letter", ValueForm.Character) { LastCharacter = '\x7F' };
    public static readonly PlcType Note = new TestType("Note", ValueForm.Text) { LongestText = 100, LastCharacter = '\x7F' };
    public static readonly PlcType Glyph = new TestType("Glyph", ValueForm.Character);
    public static readonly PlcType Prose = new TestType("Prose", ValueForm.Text) { LongestText = 1000 };
    public static readonly PlcType Day = new TestType("Day", ValueForm.Date) { Earliest = new DateTime(2000, 1, 1), Latest = new DateTime(2099, 12, 31) };
    public static readonly PlcType Clock = new TestType("Clock", ValueForm.TimeOfDay);
    public static readonly PlcType Span = new TestType("Span", ValueForm.Duration);
    public static readonly PlcType Stamp = new TestType("Stamp", ValueForm.Moment) { Earliest = new DateTime(1980, 1, 1), Latest = new DateTime(2080, 1, 1).AddTicks(-1) };

    private static readonly PlcType[] Every =
        [Flag, Tiny, Octet, Level, Small, Half, Count, Tally, Large, Huge, Ratio, Measure, Letter, Glyph, Note, Prose, Day, Clock, Span, Stamp];

    private TestTypes()
    {
    }

    public IReadOnlyList<PlcType> All => Every;

    // The type of that name, or null.
    public static PlcType? Named(string name) => Every.FirstOrDefault(type => type.Name == name);

    public PlcType? Parse(string written, string path, List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (Named(written) is { } type)
        {
            return type;
        }

        errors.Add(new ConfigurationError(path, TypeUnknown, $"'{written}' is no test type."));
        return null;
    }

    private sealed record TestType : PlcType
    {
        public TestType(string name, ValueForm form)
            : base(name, form)
        {
        }
    }
}
