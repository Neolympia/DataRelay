namespace DataRelay.Protocols.OpcUa;

// A session opened with a PLC's certificate, which taking the trust away
// has to end, whatever it was opened for.
internal interface IWithdrawable
{
    // Completes when the session ends for any reason.
    Task SessionLost { get; }

    void Withdraw();
}
