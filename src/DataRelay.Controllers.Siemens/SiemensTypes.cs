using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Controllers.Siemens;

// An S7-1500's data types as TIA Portal declares them, named after its own
// (TimeOfDay for TIME_OF_DAY, DateAndTime for DATE_AND_TIME), the vocabulary
// of the controller's tag list: bending them to .NET naming would make the
// mapping harder to verify against the PLC program by eye. An array is not a
// type of its own: a tag's Elements makes it an array of its type. A CHAR and
// a STRING hold one byte a character, read as Latin-1: each byte is the
// character of the same number, so a character past it has no byte. A WCHAR
// and a WSTRING hold UTF-16. The dates run over the ranges Siemens gives for
// each type: a DATE from 1990-01-01 to 2168-12-31, a DATE_AND_TIME to the
// millisecond up to the end of 2089, a DTL from 1970-01-01 to the end of
// 2554. A TIME counts milliseconds in a DInt, a TIME_OF_DAY milliseconds
// since midnight in a UDInt.
[SuppressMessage(
    "Naming",
    "CA1720:Identifier contains type name",
    Justification = "Each type is named as TIA Portal names it, String and Int among them.")]
public sealed class SiemensTypes : IPlcTypes
{
    public const string TypeUnknown = "config.plcType.siemensUnknown";

    public const string TypeCase = "config.plcType.siemensCase";

    // What a STRING holds at most; a longer tag cannot exist on the PLC.
    public const int MaxStringLength = 254;

    // What a WSTRING holds at most.
    public const int MaxWStringLength = 16382;

    private const char LastLatin1 = 'ÿ';

    private static readonly DateTime Epoch = new(1990, 1, 1);

    public static readonly SiemensTypes Instance = new();

    public static readonly SiemensType Bool = new("Bool", ValueForm.Bit);

    public static readonly SiemensType Byte = new("Byte", ValueForm.UInt8) { ArrayIsBinary = true };

    public static readonly SiemensType Word = new("Word", ValueForm.UInt16);

    public static readonly SiemensType DWord = new("DWord", ValueForm.UInt32);

    public static readonly SiemensType LWord = new("LWord", ValueForm.UInt64);

    public static readonly SiemensType SInt = new("SInt", ValueForm.Int8);

    public static readonly SiemensType USInt = new("USInt", ValueForm.UInt8);

    public static readonly SiemensType Int = new("Int", ValueForm.Int16);

    public static readonly SiemensType UInt = new("UInt", ValueForm.UInt16);

    public static readonly SiemensType DInt = new("DInt", ValueForm.Int32);

    public static readonly SiemensType UDInt = new("UDInt", ValueForm.UInt32);

    public static readonly SiemensType LInt = new("LInt", ValueForm.Int64);

    public static readonly SiemensType ULInt = new("ULInt", ValueForm.UInt64);

    public static readonly SiemensType Real = new("Real", ValueForm.Single);

    public static readonly SiemensType LReal = new("LReal", ValueForm.Double);

    public static readonly SiemensType Char = new("Char", ValueForm.Character) { LastCharacter = LastLatin1 };

    public static readonly SiemensType WChar = new("WChar", ValueForm.Character);

    public static readonly SiemensType String = new("String", ValueForm.Text) { LongestText = MaxStringLength, LastCharacter = LastLatin1 };

    public static readonly SiemensType WString = new("WString", ValueForm.Text) { LongestText = MaxWStringLength };

    public static readonly SiemensType Date = new("Date", ValueForm.Date) { Earliest = Epoch, Latest = new DateTime(2168, 12, 31) };

    public static readonly SiemensType TimeOfDay = new("TimeOfDay", ValueForm.TimeOfDay);

    public static readonly SiemensType Time = new("Time", ValueForm.Duration);

    public static readonly SiemensType DateAndTime = new("DateAndTime", ValueForm.Moment) { Earliest = Epoch, Latest = new DateTime(2090, 1, 1).AddTicks(-1) };

    public static readonly SiemensType Dtl = new("Dtl", ValueForm.Moment) { Earliest = new DateTime(1970, 1, 1), Latest = new DateTime(2555, 1, 1).AddTicks(-1) };

    private static readonly SiemensType[] Listed =
    [
        Bool,
        Byte,
        Word,
        DWord,
        LWord,
        SInt,
        USInt,
        Int,
        UInt,
        DInt,
        UDInt,
        LInt,
        ULInt,
        Real,
        LReal,
        Char,
        WChar,
        String,
        WString,
        Date,
        TimeOfDay,
        Time,
        DateAndTime,
        Dtl,
    ];

    // Found whatever its case, so a type written in another one is named back
    // in its own.
    private static readonly Dictionary<string, SiemensType> Names = Listed.ToDictionary(type => type.Name, StringComparer.OrdinalIgnoreCase);

    private SiemensTypes()
    {
    }

    public IReadOnlyList<PlcType> All => Listed;

    // In its own case only: the file has one way of writing each type, the
    // one the editor's schema lists and completes, so two files that say the
    // same never differ by a type's case.
    public static PlcType? Named(string name) => Names.GetValueOrDefault(name) is { } type && type.Name == name ? type : null;

    public PlcType? Parse(string written, string path, List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(errors);

        if (Named(written) is { } type)
        {
            return type;
        }

        if (Names.GetValueOrDefault(written) is { } other)
        {
            errors.Add(new ConfigurationError(
                path,
                TypeCase,
                $"The Siemens PLC type '{written}' is written {other.Name}.",
                new Dictionary<string, object> { ["text"] = written, ["type"] = other.Name }));
            return null;
        }

        errors.Add(new ConfigurationError(
            path,
            TypeUnknown,
            $"'{written}' is not a Siemens PLC type, such as Bool, DInt or String.",
            new Dictionary<string, object> { ["text"] = written }));
        return null;
    }
}
