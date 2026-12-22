using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Pieces;

// Opens a connection to a database and closes it, running nothing: a new
// connection each time, since one kept from before would say the database is
// there after it went away. A cancellation comes out as one: how long to wait
// is the caller's to decide.
public interface IConnectionCheck
{
    Task<ConnectionAnswer> AskAsync(Secret connection, CancellationToken ct);
}
