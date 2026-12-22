using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Pieces;

// Asks the database what a stored procedure's parameters are. A
// cancellation comes out as one: how long to wait is the caller's to decide,
// and a wait that ran out is not an answer from the database.
public interface IProcedureSignatureReader
{
    Task<SignatureLookup> ReadAsync(Secret connectionString, string procedure, CancellationToken ct);
}
