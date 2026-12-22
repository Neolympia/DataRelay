namespace DataRelay.Engine.Pieces;

// Runs the stored procedures of a station's programs. Failures surface as
// TransactionException.
public interface IProcedureExecutor
{
    // One procedure, with its own signature. Outputs come back in the order
    // of request.Outputs as the database returned them, null for a null, for the
    // runner to carry to wherever each one goes.
    Task<IReadOnlyList<object?>> CallAsync(ProcedureCall request, CancellationToken ct);
}
