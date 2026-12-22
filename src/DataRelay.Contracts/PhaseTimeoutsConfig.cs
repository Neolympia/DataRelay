namespace DataRelay.Contracts;

// The station's default budget per kind of block, in milliseconds: reads,
// procedure calls and writes. A block may name its own when its tags or its
// stored procedure are known to be slower or faster than the rest.
public sealed record PhaseTimeoutsConfig(
    int ReadMs,
    int ExecuteMs,
    int WriteMs);
