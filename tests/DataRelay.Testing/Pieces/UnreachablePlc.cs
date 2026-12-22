using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A plant that is switched off, for a real supervisor that needs somewhere to
// connect: stations start, retry and can be replaced or removed, which is all
// the tests that reach no PLC look at.
public sealed class UnreachablePlc : IPlcSessionFactory
{
    public Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct) =>
        throw new TransactionException(new TransactionError(ErrorCode.PlcConnectFailed, "Switched off."));
}
