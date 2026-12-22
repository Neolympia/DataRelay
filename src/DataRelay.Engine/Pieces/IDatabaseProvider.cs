using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Pieces;

// One kind of database a station's procedures can run on: what reads its
// section of a station's "database" part, what reads as a connection to it,
// the types of its procedures' parameters, what reads their signatures for
// the editor when it offers that, and what runs them. A credential set for it
// keeps its name; the credential a station connects with is read by the
// engine, beside the section, whatever the provider. It holds nothing of its
// own, so a host that only keeps credentials, as a command at the terminal
// does, asks it without running the engine.
public interface IDatabaseProvider : ISectionPiece<DatabaseConnection>
{
    IConnectionFormat Format { get; }

    IConnectionCheck Check { get; }

    IParameterTypes Types { get; }

    // Null when it cannot tell a procedure's parameters: the editor is then
    // told so, and a station is applied with its procedures unchecked.
    IProcedureSignatureReader? Signatures { get; }

    // The section of a new station, which the person completes on the page.
    JsonElement NewSection();

    IProcedureExecutorFactory ExecutorsWith(ILoggerFactory loggerFactory);
}
