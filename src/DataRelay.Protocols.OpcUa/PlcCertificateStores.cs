using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Security.Certificates;

namespace DataRelay.Protocols.OpcUa;

// The operator's say over PLC certificates, on the stores under the engine's
// PKI root: rejected/, where a refused PLC lands, trusted/, which lets it
// connect, and issuer/, which holds the authorities a chain is checked
// against without trusting anything they sign.
//
// A PLC whose certificate an authority issued sends that authority's
// certificate along, and the rejected store keeps each of them as an entry of
// its own. Those companions are not listed: what an operator decides on is a
// PLC, and trusting an authority there would trust every PLC it ever signs.
internal sealed partial class PlcCertificateStores : IPlcCertificates, IDisposable
{
    private readonly OpcUaClient _client;
    private readonly ILogger<PlcCertificateStores> _logger;

    // One change at a time, so two operators acting on the same certificate
    // cannot leave it in both stores or in neither.
    private readonly SemaphoreSlim _changing = new(1, 1);

    public PlcCertificateStores(OpcUaClient client, ILogger<PlcCertificateStores> logger)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(logger);

        _client = client;
        _logger = logger;
    }

    public void Dispose() => _changing.Dispose();

    private SecurityConfiguration Security => _client.Configuration.SecurityConfiguration;

    public async Task<IReadOnlyList<PlcCertificate>> ListAsync(CancellationToken ct)
    {
        using CertificateCollection trusted = await ReadAsync(Security.TrustedPeerCertificates, ct);
        using CertificateCollection rejected = await ReadAsync(_client.Rejected, ct);
        using CertificateCollection issuers = await ReadAsync(Security.TrustedIssuerCertificates, ct);

        // A rejected PLC's authorities are still among the rejected until it
        // is trusted; the validator looks for lists in both trust stores. A
        // trusted PLC the validator still refused, for want of a list, is
        // parked again by the stack, and is listed once, as trusted.
        List<Certificate> authorities = [.. issuers, .. rejected];
        List<X509CRL> lists = [.. await ReadListsAsync(Security.TrustedIssuerCertificates, ct), .. await ReadListsAsync(Security.TrustedPeerCertificates, ct)];

        return
        [
            .. trusted.Select(certificate => Describe(certificate, CertificateStanding.Trusted, authorities, lists)),
            .. Applications(rejected)
                .Where(certificate => !trusted.Any(each => Is(each, certificate.Thumbprint)))
                .Select(certificate => Describe(certificate, CertificateStanding.Rejected, authorities, lists))
        ];
    }

    public async Task<bool> TrustAsync(string thumbprint, CancellationToken ct)
    {
        await _changing.WaitAsync(ct);
        try
        {
            using CertificateCollection rejected = await ReadAsync(_client.Rejected, ct);
            Certificate? plc = Applications(rejected).FirstOrDefault(certificate => Is(certificate, thumbprint));
            if (plc is null)
            {
                return false;
            }

            List<Certificate> issuers = IssuersOf(plc, rejected);
            using (ICertificateStore issuerStore = Security.TrustedIssuerCertificates.OpenStore(_client.Telemetry))
            {
                foreach (Certificate issuer in issuers)
                {
                    await AddOnceAsync(issuerStore, issuer, ct);
                }
            }

            using (ICertificateStore trustedStore = Security.TrustedPeerCertificates.OpenStore(_client.Telemetry))
            {
                await AddOnceAsync(trustedStore, plc, ct);
            }

            await RemoveFromRejectedAsync(plc, issuers, rejected, ct);
            Log.Trusted(_logger, plc.Subject, plc.Thumbprint);
            return true;
        }
        finally
        {
            _changing.Release();
        }
    }

    public async Task<bool> DistrustAsync(string thumbprint, CancellationToken ct)
    {
        await _changing.WaitAsync(ct);
        try
        {
            using CertificateCollection trusted = await ReadAsync(Security.TrustedPeerCertificates, ct);
            Certificate? plc = trusted.FirstOrDefault(certificate => Is(certificate, thumbprint));
            if (plc is null)
            {
                return false;
            }

            using (ICertificateStore rejectedStore = _client.Rejected.OpenStore(_client.Telemetry))
            {
                using CertificateCollection withdrawn = [plc];
                await rejectedStore.AddRejectedAsync(withdrawn, Security.MaxRejectedCertificates, ct);
            }

            using (ICertificateStore trustedStore = Security.TrustedPeerCertificates.OpenStore(_client.Telemetry))
            {
                await trustedStore.DeleteAsync(plc.Thumbprint, ct);
            }

            // The validator sees a store change at the next connection, so the
            // station's next attempt is refused already.
            int closed = _client.Use.Withdraw(plc.Thumbprint);
            using (CertificateCollection still = await ReadAsync(Security.TrustedPeerCertificates, ct))
            {
                if (still.Any(certificate => Is(certificate, thumbprint)))
                {
                    throw new IOException("The PLC's certificate could not be taken out of the trusted ones: its file may be in use, or not DataRelay's to delete.");
                }
            }

            Log.Distrusted(_logger, plc.Subject, plc.Thumbprint, closed);
            return true;
        }
        finally
        {
            _changing.Release();
        }
    }

    public async Task<bool> DiscardAsync(string thumbprint, CancellationToken ct)
    {
        await _changing.WaitAsync(ct);
        try
        {
            using CertificateCollection rejected = await ReadAsync(_client.Rejected, ct);
            Certificate? plc = Applications(rejected).FirstOrDefault(certificate => Is(certificate, thumbprint));
            if (plc is null)
            {
                return false;
            }

            await RemoveFromRejectedAsync(plc, IssuersOf(plc, rejected), rejected, ct);
            Log.Discarded(_logger, plc.Subject, plc.Thumbprint);
            return true;
        }
        finally
        {
            _changing.Release();
        }
    }

    private PlcCertificate Describe(
        Certificate certificate,
        CertificateStanding standing,
        ICollection<Certificate> authorities,
        List<X509CRL> lists) =>
        new(
            certificate.Thumbprint,
            Convert.ToHexString(SHA256.HashData(certificate.RawData)),
            certificate.Subject,
            certificate.Issuer,
            ApplicationUri(certificate),
            new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
            new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            standing,
            RevocationListMissing(certificate, authorities, lists),
            _client.Use.StationsOf(certificate.Thumbprint));

    // Every certificate of the chain an authority issued is checked against
    // that authority's list; a self-signed one has nobody to withdraw it. A
    // list past its next update counts as none, as the validator holds it.
    private static bool RevocationListMissing(Certificate plc, ICollection<Certificate> authorities, List<X509CRL> lists) =>
        new[] { plc }.Concat(IssuersOf(plc, authorities))
            .Where(certificate => !IsSelfIssued(certificate))
            .Any(certificate => !lists.Any(list => SameName(list.IssuerName, certificate.IssuerName) && list.NextUpdate > DateTime.UtcNow));

    private static bool SameName(X500DistinguishedName left, X500DistinguishedName right) =>
        left.RawData.AsSpan().SequenceEqual(right.RawData);

    // Everything in the store except the authorities: those that issued
    // another of its certificates, and those that may issue some and name no
    // application, whose PLC may have left the store before them.
    private static IEnumerable<Certificate> Applications(ICollection<Certificate> store) =>
        store.Where(certificate => !(MaySign(certificate) && ApplicationUri(certificate) is null)
            && !store.Any(other => !other.Equals(certificate) && IssuedBy(other, certificate)));

    // The chain above the PLC as far as the store holds it. An authority's
    // key is public, so anybody can put it in a certificate of their own that
    // passes for the authority's: every one that fits is kept, or a false one
    // would take the true one's place and the PLC stay refused. A root needs
    // none beside it, since only the authority can have signed it.
    private static List<Certificate> IssuersOf(Certificate plc, ICollection<Certificate> store)
    {
        List<Certificate> issuers = [];
        for (int at = -1; at < issuers.Count; at++)
        {
            Certificate current = at < 0 ? plc : issuers[at];
            if (IsSelfIssued(current))
            {
                continue;
            }

            Certificate[] signers = [.. store.Where(candidate =>
                !candidate.Equals(plc) && !candidate.Equals(current) && !issuers.Contains(candidate) && IssuedBy(current, candidate))];
            Certificate[] roots = [.. signers.Where(IsSelfIssued)];
            issuers.AddRange(roots.Length > 0 ? roots : signers);
        }

        return issuers;
    }

    // An authority that issued a certificate: its subject is the
    // certificate's issuer, it may sign certificates, and its key made this
    // one's signature, and its own if it says it issued itself. By name
    // alone, whoever answers at a PLC's address could send a false authority
    // to be kept, or to hide another certificate.
    private static bool IssuedBy(Certificate certificate, Certificate authority) =>
        SameName(certificate.IssuerName, authority.SubjectName)
        && MaySign(authority)
        && SignedWithTheKeyOf(authority, certificate)
        && (!IsSelfIssued(authority) || SignedWithTheKeyOf(authority, authority));

    private static bool IsSelfIssued(Certificate certificate) => SameName(certificate.IssuerName, certificate.SubjectName);

    private static bool SignedWithTheKeyOf(Certificate authority, Certificate certificate) =>
        Read(() =>
        {
            using X509Certificate2 signer = X509CertificateLoader.LoadCertificate(authority.RawData);
            return new X509Signature(certificate.RawData).Verify(signer);
        });

    private static bool MaySign(Certificate certificate) =>
        Read(() => certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(constraints => constraints.CertificateAuthority));

    private static string? ApplicationUri(Certificate certificate) =>
        Read(() => X509Utils.GetApplicationUrisFromCertificate(certificate) is [string uri, ..] ? uri : null);

    // A certificate comes from whoever answered at an address, before anybody
    // trusts it: what does not decode in one is as if it were not there, and
    // the others are still listed, trusted and discarded.
    private static T? Read<T>(Func<T?> fact)
    {
        try
        {
            return fact();
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException or NotSupportedException or ServiceResultException or FormatException or ArgumentException)
        {
            return default;
        }
    }

    // The PLC goes, and so does each authority of its chain no other PLC in
    // the store still needs.
    private async Task RemoveFromRejectedAsync(
        Certificate plc,
        List<Certificate> issuers,
        ICollection<Certificate> rejected,
        CancellationToken ct)
    {
        List<Certificate> others = [.. Applications(rejected).Where(certificate => !certificate.Equals(plc))];
        using ICertificateStore store = _client.Rejected.OpenStore(_client.Telemetry);
        await store.DeleteAsync(plc.Thumbprint, ct);
        foreach (Certificate issuer in issuers.Where(issuer => !others.Any(other => IssuersOf(other, rejected).Contains(issuer))))
        {
            await store.DeleteAsync(issuer.Thumbprint, ct);
        }
    }

    private static async Task AddOnceAsync(ICertificateStore store, Certificate certificate, CancellationToken ct)
    {
        using CertificateCollection held = await store.FindByThumbprintAsync(certificate.Thumbprint, ct);
        if (held.Count == 0)
        {
            await store.AddAsync(certificate, ct: ct);
        }
    }

    private async Task<CertificateCollection> ReadAsync(CertificateStoreIdentifier identifier, CancellationToken ct)
    {
        using ICertificateStore store = identifier.OpenStore(_client.Telemetry);
        return await store.EnumerateAsync(ct);
    }

    private async Task<X509CRLCollection> ReadListsAsync(CertificateStoreIdentifier identifier, CancellationToken ct)
    {
        using ICertificateStore store = identifier.OpenStore(_client.Telemetry);
        return await store.EnumerateCRLsAsync(ct);
    }

    private static bool Is(Certificate certificate, string thumbprint) =>
        string.Equals(certificate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase);

    private static partial class Log
    {
        [LoggerMessage(2010, LogLevel.Warning, "PLC certificate {Subject} ({Thumbprint}) is now trusted.")]
        public static partial void Trusted(ILogger logger, string subject, string thumbprint);

        [LoggerMessage(2011, LogLevel.Warning, "PLC certificate {Subject} ({Thumbprint}) is no longer trusted; {Closed} open session(s) closed.")]
        public static partial void Distrusted(ILogger logger, string subject, string thumbprint, int closed);

        [LoggerMessage(2012, LogLevel.Information, "Rejected PLC certificate {Subject} ({Thumbprint}) discarded.")]
        public static partial void Discarded(ILogger logger, string subject, string thumbprint);
    }
}
