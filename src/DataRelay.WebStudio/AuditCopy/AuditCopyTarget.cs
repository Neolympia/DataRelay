using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.AuditCopy;

// The syslog server the log is copied to. TrustedCertificates is PEM text: the
// authority that signed the server's certificate, or that certificate itself
// when it is self-signed, trusted instead of the machine's authorities; null
// trusts the machine's. A record built from a request or a file is checked
// with Problem before it is used.
public sealed record AuditCopyTarget(string Host, int Port, string? TrustedCertificates)
{
    // The port RFC 5425 gives syslog over TLS, which the page and the
    // command propose.
    public const int UsualPort = 6514;

    // The longest name DNS allows. CheckHostName lets longer ones through,
    // and connecting then throws.
    private const int LongestHost = 253;

    // Which server this is: the progress of a copy belongs to a server, and
    // says nothing about what another one has received.
    public string Destination => $"{Host}:{Port}";

    public Refusal? Problem()
    {
        // A file read back may hold no host at all, whatever the type says.
        if (Host is null || Host.Length > LongestHost || Uri.CheckHostName(Host) is UriHostNameType.Unknown or UriHostNameType.Basic)
        {
            return new Refusal("auditCopy.host", "The host is neither a name nor an address.");
        }

        if (Port is < 1 or > 65535)
        {
            return new Refusal("auditCopy.port", "The port is a number from 1 to 65535.");
        }

        return TrustedCertificates is null || Fingerprints().Count > 0
            ? null
            : new Refusal("auditCopy.certificate", "The trusted certificate is not PEM text holding a certificate.");
    }

    // The SHA-256 of each trusted certificate, what the log records: the text
    // itself says nothing to whoever reads an entry.
    public IReadOnlyList<string> Fingerprints()
    {
        using Certificates certificates = Trusted();
        return [.. certificates.Items.Select(each => each.GetCertHashString(HashAlgorithmName.SHA256))];
    }

    // The certificates as DataRelay writes them, and nothing else the text
    // holds: whoever may see where the log is copied to reads them.
    public string? CertificatesAlone()
    {
        using Certificates certificates = Trusted();
        return certificates.Items.Count == 0 ? null : string.Join('\n', certificates.Items.Select(each => each.ExportCertificatePem()));
    }

    // Unreadable text counts as no certificate at all.
    internal Certificates Trusted()
    {
        var items = new X509Certificate2Collection();
        try
        {
            if (TrustedCertificates is not null)
            {
                items.ImportFromPem(TrustedCertificates);
            }
        }
        catch (CryptographicException)
        {
            items.Clear();
        }

        return new Certificates(items);
    }

    // A collection does not dispose what it holds.
    internal sealed class Certificates(X509Certificate2Collection items) : IDisposable
    {
        public X509Certificate2Collection Items => items;

        public void Dispose()
        {
            foreach (X509Certificate2 each in items)
            {
                each.Dispose();
            }
        }
    }
}
