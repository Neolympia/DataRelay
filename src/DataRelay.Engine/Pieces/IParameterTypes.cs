using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Pieces;

// The types of a database's procedure parameters, as a station's execute
// blocks write them, and the words its messages use for them.
public interface IParameterTypes
{
    // The type as written, or null with the reason in errors at the path,
    // under one of the provider's codes.
    ParameterType? Parse(string? text, string path, List<ConfigurationError> errors);

    // The key of the page's text for a parameter's type, in the database's
    // own words, since its types are written as it writes them.
    string Label { get; }

    // A text type as written that holds text of any length, for a message
    // that suggests one.
    string UnboundedText { get; }

    // A parameter's name as the database's own messages write it.
    string Shown(string parameter);

    // A parameter's name as a station writes it, trimmed, without the mark
    // the database's own spelling may put before it, so that both spellings
    // name one parameter.
    string Named(string written);
}
