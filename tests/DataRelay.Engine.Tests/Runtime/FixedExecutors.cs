using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Tests.Runtime;

// Every station gets the same executor, so a test can see all the calls in
// one place whichever station made them. CrashesBeforeSuccess makes the first
// requests throw, as a provider with a bug would; Unusable refuses them, as a
// credential gone does.
internal sealed class FixedExecutors(IProcedureExecutor executor) : IStationExecutors
{
    private int _requests;

    public int CrashesBeforeSuccess { get; set; }

    public int Requests => Volatile.Read(ref _requests);

    // False once the station's credential has changed since it connected.
    public bool ExecutorsAreCurrent { get; set; } = true;

    public bool IsCurrent(IProcedureExecutor executor, DatabaseLink database) => ExecutorsAreCurrent;

    // The reason a credential refuses with, while it is set.
    public string? Unusable { get; set; }

    public bool TryCreate(
        DatabaseLink database,
        [NotNullWhen(true)] out IProcedureExecutor? made,
        [NotNullWhen(false)] out string? problem)
    {
        if (Interlocked.Increment(ref _requests) <= CrashesBeforeSuccess)
        {
            throw new InvalidOperationException("Nobody translated this one.");
        }

        problem = Unusable;
        made = problem is null ? executor : null;
        return problem is null;
    }
}
