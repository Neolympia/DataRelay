using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// A database no station ever reaches, for a real supervisor whose PLCs are
// switched off (UnreachablePlc), and for the test provider's executors when
// a test runs none. A station gets its executor before it connects, so one
// is handed out, by both, and refuses whatever is asked of it.
public sealed class NoDatabase : IStationExecutors, IProcedureExecutorFactory, IProcedureExecutor
{
    private const string NeverRun = "No station ever connects, so nothing is ever executed.";

    public bool TryCreate(
        DatabaseLink database,
        [NotNullWhen(true)] out IProcedureExecutor? executor,
        [NotNullWhen(false)] out string? problem)
    {
        executor = this;
        problem = null;
        return true;
    }

    public bool IsCurrent(IProcedureExecutor executor, DatabaseLink database) => true;

    public IProcedureExecutor Create(Secret connection) => this;

    public bool IsCurrent(IProcedureExecutor executor, Secret connection) => true;

    public Task<IReadOnlyList<object?>> CallAsync(ProcedureCall request, CancellationToken ct) => throw new InvalidOperationException(NeverRun);
}
