using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Pieces;

// A provider's executors, each made with the connection string its station's
// credential holds: the engine resolves the credential, so a provider never
// reads what else is kept.
public interface IProcedureExecutorFactory
{
    IProcedureExecutor Create(Secret connection);

    // Whether an executor still connects with the connection string given:
    // every provider answers it, since one that kept an executor made with a
    // credential that has since changed would go on reaching the old
    // database.
    bool IsCurrent(IProcedureExecutor executor, Secret connection);
}
