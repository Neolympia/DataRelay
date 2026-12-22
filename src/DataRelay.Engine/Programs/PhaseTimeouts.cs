namespace DataRelay.Engine.Programs;

// A station's default budget per kind of block, every value strictly
// positive. The parser gives each block of a program its own timeout, falling
// back to these where the block names none.
public sealed record PhaseTimeouts(
    TimeSpan Read,
    TimeSpan Execute,
    TimeSpan Write);
