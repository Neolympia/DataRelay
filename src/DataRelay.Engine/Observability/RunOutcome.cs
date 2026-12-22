namespace DataRelay.Engine.Observability;

public enum RunOutcome
{
    None,
    Running,
    Succeeded,
    Failed,

    // Cancelled by a newer start for the same transaction. Not a failure:
    // the PLC gets its answer from the run that replaced this one.
    Superseded
}
