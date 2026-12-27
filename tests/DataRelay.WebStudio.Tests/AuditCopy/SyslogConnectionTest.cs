using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using DataRelay.WebStudio.AuditCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.AuditCopy;

public sealed class SyslogConnectionTest
{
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
