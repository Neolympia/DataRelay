using System.Net.Sockets;

namespace DataRelay.WebStudio.Tests.AuditCopy;

// A clock whose first timer, the limit a connection is given, cancels the
// service and fails as a name that does not resolve does.
internal sealed class ClockFailingAtTheStop(CancellationTokenSource stop) : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        stop.Cancel();
        throw new SocketException((int)SocketError.HostNotFound);
    }
}
