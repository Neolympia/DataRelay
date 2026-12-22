using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// What the execute blocks learn of their procedures' parameters from the
// station's database: how a name is spelled and what each type written for
// a parameter asks of the value given to it. A station whose database names
// no provider has its parameters' types unread, and its blocks are still
// checked for everything else.
internal abstract class ParameterRules
{
    public static ParameterRules Unread => UnreadParameters.Instance;

    public static ParameterRules Of(IParameterTypes types) => new TypedParameters(types);

    // A parameter's name as written, so that every spelling of one parameter
    // is one name; empty when none is written.
    public abstract string Named(string? written);

    // A parameter's name as a message shows it.
    public abstract string Shown(string parameter);

    // The rule of the type written for a parameter, or null with the reason
    // in errors.
    public abstract ParameterRule? Read(string? type, string path, List<ConfigurationError> errors);
}
