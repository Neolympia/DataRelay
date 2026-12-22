using System.Collections.Concurrent;

namespace DataRelay.Protocols.OpcUa;

// Which station last presented which PLC certificate, and which sessions are
// open with each. Kept in memory only: after a restart every station connects
// again within moments and fills it back in. A station renamed or removed
// stays listed under its old certificate until then.
internal sealed class CertificateUse
{
    private readonly ConcurrentDictionary<string, string> _presented = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<object, OpenSession> _open = new();

    // A PLC replaced by another keeps its station's name, so the station is
    // listed under the newest certificate only.
    public void Presented(string station, string thumbprint) => _presented[station] = thumbprint;

    // Lost completes when the session ends for any reason, which is when it
    // stops counting; withdraw ends it.
    public void Opened(string thumbprint, Task lost, Action withdraw)
    {
        ArgumentNullException.ThrowIfNull(lost);

        var key = new object();
        _open[key] = new OpenSession(thumbprint, withdraw);
        lost.ContinueWith(_ => Forget(key), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public IReadOnlyList<string> StationsOf(string thumbprint) =>
        [.. _presented.Where(pair => Same(pair.Value, thumbprint)).Select(pair => pair.Key).Order(StringComparer.OrdinalIgnoreCase)];

    // Ends every open session made with the certificate and says how many.
    public int Withdraw(string thumbprint)
    {
        int count = 0;
        foreach (OpenSession session in _open.Values.Where(session => Same(session.Thumbprint, thumbprint)))
        {
            session.Withdraw();
            count++;
        }

        return count;
    }

    private void Forget(object key) => _open.TryRemove(key, out _);

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private sealed record OpenSession(string Thumbprint, Action Withdraw);
}
