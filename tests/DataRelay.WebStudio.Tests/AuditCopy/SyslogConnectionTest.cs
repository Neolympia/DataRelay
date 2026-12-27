using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using DataRelay.WebStudio.AuditCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.AuditCopy;

public sealed class SyslogConnectionTest
{
    // The copy goes over TLS 1.2 or 1.3, whatever the system would still
    // agree to. Risk: on an older system, the audit log readable by whoever
    // is between DataRelay and the server.
    [Fact]
    public void TheCopy_GoesOverTls12Or13Alone()
    {
        SslClientAuthenticationOptions options = SyslogConnection.Options(new AuditCopyTarget("syslog.plant", AuditCopyTarget.UsualPort, null), []);

#pragma warning disable CA5398 // The value under test
        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, options.EnabledSslProtocols);
#pragma warning restore CA5398
    }

    // With this computer's own authorities trusted, a certificate whose issuer
    // is missing is refused, and nothing is asked of the address it names for
    // that issuer. The certificate is read before it is trusted, so whoever
    // answers at the syslog server's address would otherwise have DataRelay
    // call any address of the plant's network they write in it.
    [Fact]
    public async Task AnIssuerNamedByTheCertificate_IsNotDownloaded()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var named = new TcpListener(IPAddress.Loopback, 0);
        named.Start();
        Task<Socket> asked = named.AcceptSocketAsync(ct).AsTask();
        // Its own path, since Windows remembers what it did for an address.
        var issuerAt = new Uri($"http://127.0.0.1:{((IPEndPoint)named.LocalEndpoint).Port}/{Guid.NewGuid():N}.cer");
        await using var server = new SyslogListener(issuerAt: issuerAt);

        Task opening = SyslogConnection.OpenAsync(server.Target with { TrustedCertificates = null }, AuditCopyTiming.Product, TimeProvider.System, ct);
        Task first = await Task.WhenAny(opening, asked);

        Assert.Same(opening, first);
        await Assert.ThrowsAsync<AuthenticationException>(() => opening);
        Assert.False(asked.IsCompleted);
        named.Stop();
        await Assert.ThrowsAnyAsync<Exception>(() => asked);
    }
}
