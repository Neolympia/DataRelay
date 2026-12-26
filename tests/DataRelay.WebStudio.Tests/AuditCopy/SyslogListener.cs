using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DataRelay.WebStudio.AuditCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.AuditCopy;

// A syslog server over real TLS on loopback: it reads frames as RFC 5425 lays
// them out and keeps what it received. Whether a real server agrees with this
// reading is tried by hand against rsyslog.
internal sealed class SyslogListener : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<string> _messages = [];
    private readonly List<TcpClient> _clients = [];
    private readonly Task _accepting;
    private readonly bool _closesAtOnce;
    private readonly TimeSpan? _closesAfter;
    private readonly bool _talks;
    private int _accepted;

    // closesAtOnce: finishes TLS, then closes, as a server refusing this
    // client or shutting down does. closesAfter: finishes TLS, then closes
    // after that long, as a server shutting down a moment after accepting does.
    // talks: finishes TLS, then sends without end and reads nothing, as no
    // syslog server does.
    public SyslogListener(string certificateName = "localhost", int port = 0, bool closesAtOnce = false, TimeSpan? closesAfter = null, bool talks = false)
    {
        _talks = talks;
        _closesAtOnce = closesAtOnce;
        _closesAfter = closesAfter;
        _certificate = NewCertificate(certificateName);
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    // The connections accepted so far, those dropped included.
    public int Accepted => Volatile.Read(ref _accepted);

    public string CertificatePem => _certificate.ExportCertificatePem();

    public AuditCopyTarget Target => new("localhost", Port, CertificatePem);

    public IReadOnlyList<string> Messages
    {
        get
        {
            lock (_messages)
            {
                return [.. _messages];
            }
        }
    }

    // The text of each message, what follows the header's seven fields.
    public IReadOnlyList<string> Lines => [.. Messages.Select(message => message.Split(' ', 8)[7])];

    // The connections open now are dropped as a server's crash would.
    public void DropConnections()
    {
        lock (_clients)
        {
            foreach (TcpClient client in _clients)
            {
                client.Dispose();
            }

            _clients.Clear();
        }
    }

    public async ValueTask DisposeAsync()
    {
        // The listener is stopped only once nothing accepts any more: stopped
        // between two accepts, the second would fail as not listening.
        await _stop.CancelAsync();
        await _accepting;
        _listener.Stop();
        DropConnections();
        _certificate.Dispose();
        _stop.Dispose();
    }

    private static X509Certificate2 NewCertificate(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using X509Certificate2 made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // Windows' TLS needs the key in a form it can find again.
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }

    private async Task AcceptAsync()
    {
        List<Task> connections = [];
        try
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                lock (_clients)
                {
                    _clients.Add(client);
                }

                Interlocked.Increment(ref _accepted);

                connections.Add(ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            await Task.WhenAll(connections);
        }
    }

    // A client refused, or gone, ends only its own connection.
    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            await using var stream = new SslStream(client.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token);
            if (_closesAtOnce)
            {
                client.Dispose();
                return;
            }

            if (_closesAfter is { } after)
            {
                await Task.Delay(after, _stop.Token);
                client.Dispose();
                return;
            }

            while (_talks)
            {
                await stream.WriteAsync(new byte[1024], _stop.Token);
            }

            while (await ReadFrameAsync(stream) is { } message)
            {
                lock (_messages)
                {
                    _messages.Add(message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
        {
            client.Dispose();
        }
    }

    private async Task<string?> ReadFrameAsync(SslStream stream)
    {
        var length = new StringBuilder();
        byte[] one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one, _stop.Token) == 0)
            {
                return null;
            }

            if (one[0] == ' ')
            {
                break;
            }

            Assert.InRange(one[0], (byte)'0', (byte)'9');
            length.Append((char)one[0]);
        }

        byte[] message = new byte[int.Parse(length.ToString(), System.Globalization.CultureInfo.InvariantCulture)];
        await stream.ReadExactlyAsync(message, _stop.Token);
        return Encoding.UTF8.GetString(message);
    }
}
