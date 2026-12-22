using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Observability;

// What the engine looks like at one instant. State snapshots are immutable and
// built on demand, so whoever reads them - an API, a dashboard, a future audit
// exporter - never touches the live state or blocks a run.
public sealed record EngineSnapshot(
    long Version,
    IReadOnlyList<StationSnapshot> Stations);

public sealed record StationSnapshot(
    string Name,
    string Address,
    StationStatus Status,

    // When the station entered the status above, which is what turns a state
    // into "connected for 4 minutes" or "retrying for two days".
    DateTimeOffset Since,
    string? LastConnectionError,

    // What the current session warns of, one per code: the station works,
    // less well than the PLC's own settings would let it.
    IReadOnlyList<PlcWarning> Warnings,
    IReadOnlyList<TransactionSnapshot> Transactions);

public sealed record TransactionSnapshot(
    string Name,
    string ProcedureName,
    long Runs,
    long Failures,
    RunOutcome LastOutcome,
    DateTimeOffset? LastRunAt,
    double? LastDurationMs,

    // The very message the PLC was given, localised and truncated the same
    // way, so the dashboard and the panel never disagree.
    string? LastErrorMessage,

    // How often its start condition is read, in milliseconds; null when the
    // protocol hears its changes its own way. Shown so whoever watches knows
    // the PLC is polled.
    int? OverclockMs);
