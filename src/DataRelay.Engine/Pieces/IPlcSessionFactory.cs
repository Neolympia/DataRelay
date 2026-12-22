namespace DataRelay.Engine.Pieces;

public interface IPlcSessionFactory
{
    // Establishes a secured session to the station's PLC. Failures surface as
    // TransactionException so the station can decide how long to wait before
    // trying again.
    Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct);
}
