using System.Text.Json;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Pieces;

// A piece that reads a section of a station: a protocol in the "plc" part,
// a provider in the "database" part, the section named as the piece is.
public interface ISectionPiece<out TConnection> : IPiece
    where TConnection : class
{
    // What its section describes, or null with the reasons in errors, at the
    // path of the section the engine gives and its fields.
    TConnection? Parse(JsonElement section, string path, List<ConfigurationError> errors);

    // The section as the studio writes it, its keys in their case and its
    // defaults filled in, so that two files are compared by what they say;
    // as written when it does not read.
    JsonElement Rewritten(JsonElement section);
}
