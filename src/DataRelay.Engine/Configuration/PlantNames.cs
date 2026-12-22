using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Configuration;

// What in a station names the plant, for whoever hides it from the process
// logs (LogAliases) before any log can quote it.
public static class PlantNames
{
    // The station, what its PLC's connection says names it, its
    // transactions, its procedures as written and by their bare name, since
    // a database's messages may quote either.
    public static IEnumerable<string> In(Station station)
    {
        ArgumentNullException.ThrowIfNull(station);
        yield return station.Name;
        foreach (string name in station.PlcConnection.Names)
        {
            yield return name;
        }

        foreach (TransactionProgram transaction in station.Transactions)
        {
            yield return transaction.Name;
            foreach (ExecuteStep execute in transaction.Steps.OfType<ExecuteStep>())
            {
                yield return execute.Procedure;
                yield return execute.Procedure[(execute.Procedure.LastIndexOf('.') + 1)..].Trim('[', ']');
            }
        }
    }

    // The same with the names of the connection its credential holds, read as
    // its credential's provider reads it: a database driver's errors quote
    // the server, the database and the login.
    public static IEnumerable<string> In(Station station, ISecretResolver secrets, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(catalog);
        return In(station).Concat(
            secrets.Resolve(station.Database.Credential) is { } credential && catalog.Provider(credential.Provider) is { } provider
                ? provider.Format.NamesIn(credential.Connection)
                : []);
    }
}
