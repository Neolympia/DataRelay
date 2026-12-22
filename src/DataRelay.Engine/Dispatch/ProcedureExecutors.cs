using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Dispatch;

// The executors of every provider compiled in, each station's made by the
// provider its database link holds, with the connection its credential
// holds.
public sealed class ProcedureExecutors : IStationExecutors
{
    private readonly Dictionary<IDatabaseProvider, IProcedureExecutorFactory> _factories;
    private readonly PieceCatalog _catalog;
    private readonly ISecretResolver _secrets;

    public ProcedureExecutors(PieceCatalog catalog, ISecretResolver secrets, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _catalog = catalog;
        _secrets = secrets;
        _factories = new Dictionary<IDatabaseProvider, IProcedureExecutorFactory>(ReferenceEqualityComparer.Instance);
        foreach (IDatabaseProvider provider in catalog.Providers)
        {
            _factories.Add(provider, provider.ExecutorsWith(loggerFactory));
        }
    }

    public bool TryCreate(
        DatabaseLink database,
        [NotNullWhen(true)] out IProcedureExecutor? executor,
        [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(database);

        IProcedureExecutorFactory factory = FactoryOf(database);
        if (!DatabaseCredential.TryConnectionOf(database, _secrets, _catalog, out Secret? connection, out ConfigurationError? refused))
        {
            executor = null;
            problem = refused.Message;
            return false;
        }

        executor = factory.Create(connection);
        problem = null;
        return true;
    }

    // A credential nobody can read now, or set again for another provider,
    // is not a reason to stop a station: the running value is the only one
    // there is, and the next apply refuses the station with the reason.
    public bool IsCurrent(IProcedureExecutor executor, DatabaseLink database)
    {
        ArgumentNullException.ThrowIfNull(database);

        IProcedureExecutorFactory factory = FactoryOf(database);
        return !DatabaseCredential.TryConnectionOf(database, _secrets, _catalog, out Secret? connection, out _)
            || factory.IsCurrent(executor, connection);
    }

    // A validated station's provider is one of the catalog the engine was
    // made with, so a missing one is a registration forgotten, not a
    // station's fault.
    private IProcedureExecutorFactory FactoryOf(DatabaseLink database) =>
        _factories.TryGetValue(database.Provider, out IProcedureExecutorFactory? factory)
            ? factory
            : throw new InvalidOperationException($"Database provider '{database.Provider.Name}' is not in the catalog.");
}
