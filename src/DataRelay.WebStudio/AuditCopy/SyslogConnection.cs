using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;

namespace DataRelay.WebStudio.AuditCopy;

// One TLS connection to a syslog server. The name in the server's certificate
// is always checked against the host; revocation is not, because a factory's
// network rarely reaches the servers that publish it, and a check that cannot
// complete would stop the copy.
public sealed class SyslogConnection : IAsyncDisposable
{
    // Far more than a server says by mistake.
    private const int MostHeard = 64 * 1024;

    private readonly TcpClient _client;
    private readonly SslStream _stream;
    private readonly TimeSpan _writing;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _closing = new();

    private SyslogConnection(TcpClient client, SslStream stream, TimeSpan writing, TimeProvider clock)
    {
        _client = client;
        _stream = stream;
        _writing = writing;
        _clock = clock;
        Closed = WatchAsync();
    }

    // Completes, and never fails, when the server closes the connection or it
    // breaks. A server sends nothing back on this protocol, so a read that
    // ends is the only news of a closed connection there is before writing
    // into it, and one that keeps sending is no syslog server: the
    // connection counts as closed.
    public Task Closed { get; }

    public static async Task<SyslogConnection> OpenAsync(AuditCopyTarget target, AuditCopyTiming timing, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(timing);

        using var limit = new CancellationTokenSource(timing.Connecting, clock);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);

        TcpClient? client = new();
        SslStream? stream = null;
        try
        {
            await client.ConnectAsync(target.Host, target.Port, either.Token);
            KeepAlive(client.Client);

            stream = new SslStream(client.GetStream());
            using AuditCopyTarget.Certificates trusted = target.Trusted();
            await stream.AuthenticateAsClientAsync(Options(target, trusted.Items), either.Token);

            var connection = new SyslogConnection(client, stream, timing.Writing, clock);
            client = null;
            stream = null;
            return connection;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"No connection to {target.Destination} in time.", ex);
        }
        finally
        {
            stream?.Dispose();
            client?.Dispose();
        }
    }

    // A server that stops reading must not hold the copy for ever, so a write
    // has a limit even though the connection looks healthy.
    public async Task WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        await _stream.WriteAsync(bytes, ct).AsTask().WaitAsync(_writing, _clock, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        await Closed;
        await _stream.DisposeAsync();
        _client.Dispose();
        _closing.Dispose();
    }

    public static SslClientAuthenticationOptions Options(AuditCopyTarget target, X509Certificate2Collection trusted)
    {
        ArgumentNullException.ThrowIfNull(target);

        // Whoever answers at the address chooses its certificate, and with it
        // the addresses a missing issuer would be downloaded from before
        // anything is trusted: none is, and a server sends its intermediates.
        var policy = new X509ChainPolicy
        {
            TrustMode = target.TrustedCertificates is null ? X509ChainTrustMode.System : X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true,
        };
        policy.CustomTrustStore.AddRange(trusted);
        return new SslClientAuthenticationOptions
        {
            TargetHost = target.Host,
            CertificateChainPolicy = policy,
            // Named rather than left to the operating system: an older system
            // would still agree to TLS 1.0 or 1.1, and the log must not.
#pragma warning disable CA5398 // Deliberate: see the comment above
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
#pragma warning restore CA5398
        };
    }

    // A server that vanished without closing anything sends no news at all;
    // the operating system's probes find out within a minute.
    private static void KeepAlive(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
    }

    private async Task WatchAsync()
    {
        // Off the thread that opens the connection, which reads that never
        // have to wait would hold.
        await Task.Yield();
        byte[] ignored = new byte[256];
        try
        {
            int heard = 0;
            while (heard < MostHeard && await _stream.ReadAsync(ignored, _closing.Token) is > 0 and int read)
            {
                heard += read;
            }
        }
        catch (Exception)
        {
            // Whatever ended the read is the news this method is waiting for,
            // and it promises never to fail.
        }
    }
}
