using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Dispatch;

// A station's executor, made by the provider its database link holds with
// the connection its credential holds.
public interface IStationExecutors
{
    // False, with the reason, when the credential is gone or was set again
    // for another provider: the station's fault, which only applying it again
    // can mend, never a bug to throw.
    bool TryCreate(
        DatabaseLink database,
        [NotNullWhen(true)] out IProcedureExecutor? executor,
        [NotNullWhen(false)] out string? problem);

    // Whether an executor still connects as the database's credential now
    // says. Every implementation answers it: one that skipped it would leave
    // a station on a database nobody checked.
    bool IsCurrent(IProcedureExecutor executor, DatabaseLink database);
}
