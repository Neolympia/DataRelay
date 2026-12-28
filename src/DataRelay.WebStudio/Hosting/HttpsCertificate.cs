using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Hosting;

// The certificate the studio shows on the network. Provided is true when it
// came from whoever runs the plant - usually signed by the company's own
// authority, which its browsers already trust - and false when DataRelay made
// it for itself.
public sealed class HttpsCertificate(X509Certificate2 certificate, bool provided, bool created) : IDisposable
{
    public const string CertificateVariable = "DATARELAY_HTTPS_CERT";
    public const string KeyVariable = "DATARELAY_HTTPS_KEY";
    public const string PasswordVariable = "DATARELAY_HTTPS_CERT_PASSWORD";

    public X509Certificate2 Certificate { get; } = certificate;

    public bool Provided { get; } = provided;

    public bool Created { get; } = created;

    // Why DataRelay's own could not be read or kept, and one made for this
    // start alone serves; null for any other.
    public string? NotKept { get; private init; }

    // SHA-256, as browsers show it, so the two can be compared by eye.
    public string Fingerprint => string.Join(':', Convert.ToHexString(Certificate.GetCertHash(HashAlgorithmName.SHA256)).Chunk(2).Select(pair => new string(pair)));

    public void Dispose() => Certificate.Dispose();

    // Whether whoever runs the plant named a certificate of their own, which
    // then takes the place of DataRelay's.
    internal static bool PlantProvides() => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(CertificateVariable));

    // A file named but not usable is an error, as a wrong proxy entry is: it
    // is a mistake made while installing, and should be seen then. With no
    // file named, DataRelay uses its own, kept under ownKeyPassword.
    public static HttpsCertificate? Load(string dataDirectory, Secret ownKeyPassword, TimeProvider clock, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(ownKeyPassword);

        error = null;
        string? file = Environment.GetEnvironmentVariable(CertificateVariable);
        if (string.IsNullOrWhiteSpace(file))
        {
            try
            {
                (X509Certificate2 own, bool created) = SelfSignedCertificate.GetOrCreate(
                    SelfSignedCertificate.FileIn(dataDirectory), SelfSignedCertificate.Names.OfThisMachine(), ownKeyPassword, clock);
                return new HttpsCertificate(own, provided: false, created);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A full disk must not stop the stations over a certificate
                // the page alone needs.
                return Temporary(clock, ex.Message);
            }
        }

        return LoadPlants(file, out error);
    }

    // For the pages served while the data key is locked or will not open,
    // when they answer the network: the plant's certificate, or, since
    // DataRelay's own opens under the data key, one made for this start alone
    // and never written.
    public static HttpsCertificate? ForKeyPages(TimeProvider clock, out string? error)
    {
        ArgumentNullException.ThrowIfNull(clock);

        error = null;
        string? file = Environment.GetEnvironmentVariable(CertificateVariable);
        if (!string.IsNullOrWhiteSpace(file))
        {
            return LoadPlants(file, out error);
        }

        return Temporary(clock);
    }

    // One made for this start alone and never written.
    public static HttpsCertificate Temporary(TimeProvider clock, string? notKept = null)
    {
#pragma warning disable CA2000 // The HttpsCertificate returned owns it and disposes it
        return new HttpsCertificate(SelfSignedCertificate.CreateTemporary(SelfSignedCertificate.Names.OfThisMachine(), clock), provided: false, created: true) { NotKept = notKept };
#pragma warning restore CA2000
    }

    private static HttpsCertificate? LoadPlants(string file, out string? error)
    {
        error = null;
        try
        {
            X509Certificate2 loaded = LoadProvided(file, Environment.GetEnvironmentVariable(KeyVariable), Environment.GetEnvironmentVariable(PasswordVariable));
            if (!loaded.HasPrivateKey)
            {
                loaded.Dispose();
                error = $"{CertificateVariable}: {file} holds no private key; for a PEM certificate, name the key file in {KeyVariable}.";
                return null;
            }

            return new HttpsCertificate(loaded, provided: true, created: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            error = $"{CertificateVariable}: {file} could not be read: {ex.Message}";
            return null;
        }
    }

    // PFX (.pfx, .p12) with an optional password, or PEM with the key in its
    // own file or in the same one, the key encrypted under that password or
    // in clear. A PEM pair is passed once through PKCS#12 because Windows
    // will not use a key that exists only in memory for TLS.
    public static X509Certificate2 LoadProvided(string file, string? keyFile, string? password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        string extension = Path.GetExtension(file);
        if (extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".p12", StringComparison.OrdinalIgnoreCase))
        {
            return X509CertificateLoader.LoadPkcs12FromFile(file, password);
        }

        // A certificate alone, with no key anywhere, is loaded as it is, so
        // the caller can say what is missing rather than pass on a parse error.
        if (string.IsNullOrWhiteSpace(keyFile) && !PemText.HoldsPrivateKey(File.ReadAllText(file)))
        {
            return X509CertificateLoader.LoadCertificateFromFile(file);
        }

        string? key = string.IsNullOrWhiteSpace(keyFile) ? null : keyFile;
        bool encrypted = File.ReadAllText(key ?? file).Contains("-----BEGIN ENCRYPTED PRIVATE KEY-----", StringComparison.Ordinal);
        using X509Certificate2 pem = encrypted
            ? X509Certificate2.CreateFromEncryptedPemFile(file, password ?? string.Empty, key)
            : X509Certificate2.CreateFromPemFile(file, key);
        return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), password: null);
    }
}
