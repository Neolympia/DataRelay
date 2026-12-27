using System.Diagnostics.CodeAnalysis;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa;

// A session opened to read one level of a PLC's tree and closed right after:
// a controller has only a few sessions, and opening one takes about a tenth
// of a second. Trust taken away while it reads cancels the reading.
internal sealed class BrowseSession(ISession session) : IWithdrawable, IAsyncDisposable
{
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _withdrawn = new();

    public ISession Session => session;

    public Task SessionLost => _lost.Task;

    public CancellationToken Withdrawn => _withdrawn.Token;

    public void Withdraw()
    {
        try
        {
            _withdrawn.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already closed: nothing left to end.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed close changes nothing for the caller; the reading's own outcome is passed on.")]
    public async ValueTask DisposeAsync()
    {
        _lost.TrySetResult();
        try
        {
            // Waited for no longer than a station's: the look's turn is held
            // until the close ends.
            using var bounded = new CancellationTokenSource(OpcUaPlcSession.CloseWait);
            await session.CloseAsync((int)OpcUaPlcSession.CloseWait.TotalMilliseconds, closeChannel: true, bounded.Token);
        }
        catch (Exception)
        {
            // Closing a session whose link is already gone fails by definition,
            // in whatever exception the layer that lost it throws; the reading
            // is over either way, and its own outcome is what the caller needs.
        }
        finally
        {
            session.Dispose();
            _withdrawn.Dispose();
        }
    }
}
