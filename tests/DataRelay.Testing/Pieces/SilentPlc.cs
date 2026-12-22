using System.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A plant that never answers, for a real supervisor whose station must stay as
// a test puts it: the runner says it is connecting once and then waits until
// it is stopped, so no retry changes the station's state behind the test.
public sealed class SilentPlc : IPlcSessionFactory
{
    public async Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        throw new UnreachableException("An endless wait ends only when cancelled.");
    }
}
