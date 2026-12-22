using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging;

namespace DataRelay.Protocols.OpcUa;

// The SDK writes the engine's own private keys with triple DES and HMAC-SHA1
// and has no option for anything else, though it reads any PKCS#12. So at the
// start, once it has made or loaded them, every key file not under AES-256 is
// replaced by one that is, holding the same certificate and key: no PLC has
// to trust it again.
internal static partial class KeysUnderAes256
{
    // The encoded identifier of AES-256-CBC, 2.16.840.1.101.3.4.1.42: a
    // PKCS#12 names its ciphers in the clear.
    private static ReadOnlySpan<byte> Aes256Cbc => [0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x01, 0x2A];

    // A key that cannot be rewritten still opens, or was never one of the
    // engine's: it is reported and left for the next start, since stopping
    // here would stop every station.
    public static void Rewrite(string pkiRoot, Secret password, ILogger logger)
    {
        foreach (string file in Directory.GetFiles(Path.Combine(pkiRoot, "private"), "*.pfx"))
        {
            try
            {
                byte[] kept = File.ReadAllBytes(file);
                if (kept.AsSpan().IndexOf(Aes256Cbc) < 0)
                {
                    ReplacedFile.Write(file, UnderAes256(kept, password.Reveal()));
                }
            }
            catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
            {
                Log.NotRewritten(logger, exception, file);
            }
        }
    }

    private static byte[] UnderAes256(byte[] kept, string password)
    {
        // Ephemeral, so that loading leaves no copy of the key in Windows' own
        // key folder.
        using X509Certificate2 own = X509CertificateLoader.LoadPkcs12(
            kept, password, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        return own.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, password);
    }

    private static partial class Log
    {
        [LoggerMessage(2004, LogLevel.Warning, "The private key file '{File}' could not be rewritten under AES-256 and stays as it was; it is tried again at the next start.")]
        public static partial void NotRewritten(ILogger logger, Exception exception, string file);
    }
}
