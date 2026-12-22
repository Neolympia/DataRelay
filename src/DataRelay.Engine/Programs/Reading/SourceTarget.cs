using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// Where a value is going, for the messages about a value that cannot go
// there. The description is the English phrase; the values carry the same
// information to a translation, and each kind of target has its own codes
// because a phrase slotted into a sentence cannot be translated.
internal sealed class SourceTarget(string description, string datumCode, string valueCode, IReadOnlyDictionary<string, object> values)
{
    public static SourceTarget Parameter(ValueFamily family) => new(
        $"a parameter of {DataTypes.Describe(family)}",
        ProgramCodes.SourceDatumIntoParameter,
        ProgramCodes.SourceValueForParameter,
        new Dictionary<string, object> { ["family"] = family.ToString() });

    public static SourceTarget Variable(PlcType type) => new(
        $"a {type} variable",
        ProgramCodes.SourceDatumIntoVariable,
        ProgramCodes.SourceValueForVariable,
        new Dictionary<string, object> { ["target"] = type.Name });

    // A tag's type as a person reads it, an array's with its elements.
    public static SourceTarget Tag(string type) => new(
        $"a {type} tag",
        ProgramCodes.SourceDatumIntoTag,
        ProgramCodes.SourceValueForTag,
        new Dictionary<string, object> { ["target"] = type });

    // A datum whose kind does not fit here.
    public ConfigurationError DatumRefused(string name, DatumShape shape, string path) => new(
        path,
        datumCode,
        $"'{name}' is {shape.Text} and cannot go into {description}.",
        With(("name", name), ("type", shape.Text)));

    // A fixed value that is none of the target's.
    public ConfigurationError ValueRefused(string text, string path) => new(
        path,
        valueCode,
        $"'{text}' is not a valid value for {description}.",
        With(("text", text)));

    private Dictionary<string, object> With(params (string Key, object Value)[] more)
    {
        Dictionary<string, object> all = new(values);
        foreach ((string key, object value) in more)
        {
            all[key] = value;
        }

        return all;
    }
}
