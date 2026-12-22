namespace DataRelay.Engine.Search;

public enum SearchState
{
    Running,

    // Every address and every cable was gone through.
    Finished,

    // A person stopped it, or DataRelay is stopping.
    Stopped,

    // A fault, which the log tells, ended it.
    Failed,

    // It reached the longest time a search may take.
    OutOfTime,
}
