using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Hosting;

// The certificate DataRelay makes for itself when nobody has given it one,
// so that a plant without an IT department still gets an encrypted studio.
// Browsers warn about it, since nobody they trust vouches for it; the
// fingerprint in the log is what lets a person check they are looking at
// this machine and not at something in between.
//
// It is kept and reused, because every new one means another warning to
// click through. Its private key is kept under a password drawn from the
// data key (DataSeal.PasswordFor), so a copy of the data folder does not
// carry it; a file that password cannot open, written under another data
// key, is made again like a missing one. A new one is made otherwise only
// when the old one is about to expire or no longer names this machine - its
// name or an IPv4 address changed - since a browser would refuse it then
// anyway.
public static class SelfSignedCertificate
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(2 * 365);
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    // The use the key password is drawn from the data key for.
    public const string KeyPasswordUse = "HTTPS private key";

    private const string SubjectPrefix = "CN=DataRelay ";
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "https", "certificate.pfx");

    // Returns the certificate and whether it was made just now.
    public static (X509Certificate2 Certificate, bool Created) GetOrCreate(string file, Names names, Secret keyPassword, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(keyPassword);
        ArgumentNullException.ThrowIfNull(clock);

        DateTimeOffset now = clock.GetUtcNow();
        string password = keyPassword.Reveal();
        if (File.Exists(file) && Read(file, password) is { } existing)
        {
            if (existing.NotAfter.ToUniversalTime() - now.UtcDateTime > RenewBefore && names.CoveredBy(existing))
            {
                return (existing, false);
            }

            existing.Dispose();
        }

        byte[] pfx = Create(names, now, password);
        Save(file, pfx);
        return (X509CertificateLoader.LoadPkcs12(pfx, password), true);
    }

    // Made in memory and never written, for a start that cannot open the
    // kept one; the password only carries the key from the PKCS#12 it is made
    // as into the certificate that serves.
    public static X509Certificate2 CreateTemporary(Names names, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);

        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return X509CertificateLoader.LoadPkcs12(Create(names, clock.GetUtcNow(), password), password);
    }

    // The certificate kept in the file, or null when there is none that
    // opens; the caller disposes it. Its key is loaded to be shown, not to
    // serve: ephemeral, so loading leaves no key file behind.
    public static X509Certificate2? ReadKept(string file, Secret keyPassword)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(keyPassword);
        return File.Exists(file) ? Read(file, keyPassword.Reveal(), X509KeyStorageFlags.EphemeralKeySet) : null;
    }

    // A damaged file, or one the password cannot open, is treated as none:
    // DataRelay can always make its own certificate again, and the new
    // fingerprint goes to the log as usual. So is one whose content the
    // password does not vouch for: a PKCS#12 may carry its key and certificate
    // in clear with no code to check them by, and opens then under any
    // password, so whoever can write in the folder could have DataRelay serve
    // a certificate whose key they hold.
    private static X509Certificate2? Read(string file, string password, X509KeyStorageFlags flags = X509KeyStorageFlags.DefaultKeySet)
    {
        byte[] pfx = File.ReadAllBytes(file);
        try
        {
            var content = Pkcs12Info.Decode(pfx, out _, skipCopy: true);
            return content.IntegrityMode == Pkcs12IntegrityMode.Password && content.VerifyMac(password)
                ? X509CertificateLoader.LoadPkcs12(pfx, password, flags)
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // ECDSA P-256: every browser in use accepts it, and it is quick to make.
    private static byte[] Create(Names names, DateTimeOffset now, string password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(SubjectPrefix + names.Host, key, HashAlgorithmName.SHA256);

        var alternatives = new SubjectAlternativeNameBuilder();
        foreach (string dns in names.Dns)
        {
            alternatives.AddDnsName(dns);
        }

        foreach (IPAddress address in names.Addresses)
        {
            alternatives.AddIpAddress(address);
        }

        request.CertificateExtensions.Add(alternatives.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], false));

        // Back-dated by a day, so a client whose clock runs a little behind
        // does not see a certificate from the future.
        using X509Certificate2 certificate = request.CreateSelfSigned(now.AddDays(-1), now.Add(Lifetime));
        return certificate.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, password);
    }

    // The file holds the private key, so only DataRelay's own account may
    // read it, and it is written beside the old one and moved over it so a
    // crash never leaves half a certificate.
    private static void Save(string file, byte[] pfx)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string pending = file + ".saving";
        using (FileStream stream = PrivateFile.CreateNew(pending))
        {
            stream.Write(pfx);
        }

        File.Move(pending, file, overwrite: true);
    }

    // What a browser may call this machine: its name, its full name where
    // the network knows one, localhost, and every lasting address it has now.
    public sealed record Names(string Host, IReadOnlyList<string> Dns, IReadOnlyList<IPAddress> Addresses)
    {
        // Seen on Windows 11: Hyper-V numbers its Default Switch again at
        // every start, and only this machine's virtual machines reach it.
        private static readonly string[] InternalAdapters = ["vEthernet (Default Switch)"];

        public static Names OfThisMachine()
        {
            string host = System.Net.Dns.GetHostName();
            SortedSet<string> dns = new(StringComparer.OrdinalIgnoreCase) { "localhost", host, Environment.MachineName };
            try
            {
                string full = System.Net.Dns.GetHostEntry(host).HostName;
                if (IsNameOf(full, host))
                {
                    dns.Add(full);
                }
            }
            catch (SocketException)
            {
                // No resolver answers for this machine; its bare name will do.
            }

            List<IPAddress> addresses = [IPAddress.Loopback, IPAddress.IPv6Loopback];
            addresses.AddRange(NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses
                    .Where(unicast => !IPAddress.IsLoopback(unicast.Address) && IsLasting(unicast.Address, IsTemporary(unicast), adapter.Name))
                    .Select(unicast => unicast.Address)));

            return new Names(host, [.. dns], [.. addresses.Distinct()]);
        }

        // Whether a full name the network gives is this machine's: its own
        // name with a domain after it, of characters a certificate takes. The
        // answer may come from anybody on the network, and one that is no
        // name must neither stop the start nor renew the certificate.
        public static bool IsNameOf(string full, string host)
        {
            ArgumentNullException.ThrowIfNull(full);
            ArgumentNullException.ThrowIfNull(host);

            string bare = host.Split('.')[0];
            return full.Length <= 253
                && (full.Equals(bare, StringComparison.OrdinalIgnoreCase) || full.StartsWith(bare + ".", StringComparison.OrdinalIgnoreCase))
                && full.Split('.').All(label => label.Length is > 0 and <= 63
                    && label.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
                    && !label.StartsWith("xn--", StringComparison.OrdinalIgnoreCase));
        }

        // Only an address that lasts is named, since one that changes on its
        // own would make a new certificate, and a new browser warning, at
        // every start. Left out:
        // - IPv6 temporary addresses, which the system replaces within a day;
        // - link-local ones (169.254.x.x, fe80::), given when nothing else is;
        // - the addresses of the internal adapters above.
        public static bool IsLasting(IPAddress address, bool temporary, string adapter)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(adapter);

            byte[] bytes = address.GetAddressBytes();
            bool linkLocal = address.IsIPv6LinkLocal
                || (address.AddressFamily == AddressFamily.InterNetwork && bytes[0] == 169 && bytes[1] == 254);
            return !temporary && !linkLocal
                && !InternalAdapters.Contains(adapter, StringComparer.OrdinalIgnoreCase);
        }

        // Only Windows tells a temporary address apart; elsewhere none is
        // recognised and the certificate may name one that is soon gone.
        private static bool IsTemporary(UnicastIPAddressInformation unicast) =>
            OperatingSystem.IsWindows() && unicast.SuffixOrigin == SuffixOrigin.Random;

        // An IPv6 address the certificate lacks does not renew it: whatever
        // machine of the network announces a prefix gives this one an address
        // of that prefix, and could so have every start make a new
        // certificate, until nobody reads the browser's warning any more.
        public bool CoveredBy(X509Certificate2 certificate)
        {
            ArgumentNullException.ThrowIfNull(certificate);

            X509SubjectAlternativeNameExtension? alternatives = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
            if (alternatives is null)
            {
                return false;
            }

            HashSet<string> dns = new(alternatives.EnumerateDnsNames(), StringComparer.OrdinalIgnoreCase);
            HashSet<IPAddress> addresses = [.. alternatives.EnumerateIPAddresses()];
            return Dns.All(name => dns.Contains(InACertificate(name)))
                && Addresses.All(address => address.AddressFamily == AddressFamily.InterNetworkV6 || addresses.Contains(address));
        }

        // A certificate holds a name with letters past ASCII in the form DNS
        // uses, "xn--…".
        private static string InACertificate(string name) => new IdnMapping().GetAscii(name);
    }
}
