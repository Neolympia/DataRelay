using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// Everything a ProgramRunner needs besides its own transaction and the
// session it rides on. Built once per station per connection and shared by
// all its transactions: the executor and the gate are deliberately common,
// since the gate is what keeps a station from drowning the database.
internal sealed record RunnerContext(
    IProcedureExecutor Executor,
    SemaphoreSlim ExecuteGate,
    IStationObserver Observer,
    ILogger Logger);
