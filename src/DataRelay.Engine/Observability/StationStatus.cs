namespace DataRelay.Engine.Observability;

public enum StationStatus
{
    // Between two connection attempts, which for an unreachable PLC is where
    // a station spends most of its life.
    Waiting,
    Connecting,
    Connected,

    // Its credential is gone or was set again for another provider: the
    // station asks nothing of its PLC until it is applied again.
    CredentialUnusable
}
