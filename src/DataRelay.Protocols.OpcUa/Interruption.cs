using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// The OPC UA stack reports a request its token cut short as a
// ServiceResultException (BadRequestInterrupted), not as a cancellation.
// Under a cancelled token that exception is the cancellation it is: a block's
// timeout keeps its own code, a station stopping is not the PLC failing, and
// nothing is remembered as refused that was only cut short.
internal static class Interruption
{
    public static OperationCanceledException Cancellation(ServiceResultException ex, CancellationToken ct) => new(ex.Message, ex, ct);
}
