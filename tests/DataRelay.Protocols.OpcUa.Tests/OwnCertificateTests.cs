using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua.Security.Certificates;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// The engine's own OPC UA certificate on the SDK's real directory store: its
// private keys, the password they are kept under, and what happens when that
// password changes with the data key. No PLC is needed, since nothing here
// connects.
public sealed class OwnCertificateTests : IDisposable
{
    private static readonly Secret Password = new("the data key's password");

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-own-certificate-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Every private key file of the engine's own certificates opens only
    // with its password, so a copy of the PKI folder does not carry a key
    // that can pass for DataRelay with the PLCs. Tried with none and with
    // another password.
    [Fact]
    public async Task PrivateKeys_DoNotOpenWithoutThePassword()
    {
        (await StartAsync(Password)).Dispose();

        string[] keys = Directory.GetFiles(Path.Combine(_root, "private"));
        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(key, password: null)));
        Assert.All(keys, key => Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(key, "another password")));
    }

    // After the first start every private key file is under AES-256 with
    // HMAC-SHA256, whatever the SDK wrote, and nothing else is in the folder.
    // The algorithms are read from the files themselves. Risk: the keys that
    // pass for DataRelay with the PLCs kept under triple DES and SHA-1, which
    // a security review refuses, while the guide says otherwise.
    [Fact]
    public async Task PrivateKeys_AreKeptUnderAes256()
    {
        (await StartAsync(Password)).Dispose();

        AssertAllUnderAes256();
    }

    // Keys kept under triple DES, as the SDK writes them, are rewritten under
    // AES-256 at the next start with the same certificates, each still with
    // its private key, and nothing is set aside. Tried on every kind of key
    // the engine holds. Risk: an update after which every PLC has to trust
    // DataRelay again, or one that loses the key of a certificate.
    [Fact]
    public async Task KeysUnderTripleDes_AreRewrittenWithTheSameCertificates()
    {
        string[] before = Thumbprints(await StartAsync(Password));
        foreach (string key in Directory.GetFiles(Path.Combine(_root, "private")))
        {
            using X509Certificate2 own = X509CertificateLoader.LoadPkcs12FromFile(
                key, Password.Reveal(), X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            await File.WriteAllBytesAsync(key, own.ExportPkcs12(Pkcs12ExportPbeParameters.Pkcs12TripleDesSha1, Password.Reveal()), Ct);
            Assert.True(Names(key, TripleDes));
        }

        Assert.Equal(before, Thumbprints(await StartAsync(Password)));
        AssertAllUnderAes256();
        Assert.Equal(before, Thumbprints(await StartAsync(Password)));
        Assert.False(Directory.Exists(Path.Combine(_root, KeysOfAnotherPassword.Folder)));
    }

    // A key file that cannot be rewritten is left as it was and does not stop
    // the start. Tried with a file that is no key at all. Risk: every station
    // stopped by a stray file in the folder, or that file destroyed.
    [Fact]
    public async Task AKeyFileThatCannotBeRewritten_IsLeftAsItWas()
    {
        string stray = Path.Combine(_root, "private", "stray.pfx");
        (await StartAsync(Password)).Dispose();
        await File.WriteAllTextAsync(stray, "no key", Ct);

        (await StartAsync(Password)).Dispose();

        Assert.Equal("no key", await File.ReadAllTextAsync(stray, Ct));
    }

    // A client never accepts a PLC's certificate for being untrusted: only
    // what an operator trusted passes. Tried on a client made on a new PKI
    // folder. Risk: any host on the plant network connecting as a PLC and
    // being given the plant's data, with no one asked.
    [Fact]
    public async Task AClient_DoesNotAcceptUntrustedCertificates()
    {
        using OpcUaClient client = await StartAsync(Password);

        Assert.False(client.Configuration.SecurityConfiguration.AutoAcceptUntrustedCertificates);
    }

    // The engine's own certificates are listed as the SDK loaded them: one
    // entry for each application certificate it holds (one for each kind of
    // key it offers), in the SDK's order, each with its thumbprint, SHA-256
    // fingerprint, subject, key type and dates in UTC. Risk: a certificate
    // the operator is asked to trust at the PLC that is not one the engine
    // presents, one left out so that a PLC offering another kind of key
    // finds none to trust, or one shown with the dates of another.
    [Fact]
    public async Task TheOwnCertificates_ListEveryApplicationCertificate()
    {
        using OpcUaClient client = await StartAsync(Password);
        using CertificateEntryCollection held = client.Configuration.CertificateManager.SnapshotApplicationCertificates();
        string[] kinds = [.. client.Configuration.SecurityConfiguration.ApplicationCertificates.ConvertAll(identifier => identifier.CertificateTypeString!)];

        IReadOnlyList<OwnCertificate> listed = new OwnCertificateStore(client).List();

        Assert.True(listed.Count > 1);
        Assert.Equal(kinds, listed.Select(certificate => certificate.KeyType));
        Assert.Equal(held.Count, listed.Count);
        for (int i = 0; i < held.Count; i++)
        {
            Certificate certificate = held[i].Certificate;
            Assert.Equal(
                new OwnCertificate(
                    certificate.Thumbprint,
                    Convert.ToHexString(SHA256.HashData(certificate.RawData)),
                    certificate.Subject,
                    kinds[i],
                    new DateTimeOffset(certificate.NotBefore.ToUniversalTime()),
                    new DateTimeOffset(certificate.NotAfter.ToUniversalTime())),
                listed[i]);
        }
    }

    // The certificate made at the first start is the one used at every start
    // after, under the same password, and nothing is set aside: a new one
    // would have to be trusted again by every PLC.
    [Fact]
    public async Task IsKeptAcrossRestarts()
    {
        string first = Thumbprint(await StartAsync(Password));
        string again = Thumbprint(await StartAsync(new Secret(Password.Reveal())));

        Assert.Equal(first, again);
        Assert.False(Directory.Exists(Path.Combine(_root, KeysOfAnotherPassword.Folder)));
    }

    // Keys written under another password (a new data key after starting
    // over, or a PKI folder from before the password was drawn from it) are
    // moved aside whole, private keys and certificates, never deleted, and a
    // new certificate with a private key is made, instead of the engine
    // refusing to start; the start after keeps the new one.
    [Fact]
    public async Task AnotherPassword_SetsTheKeysAsideAndMakesNewOnes()
    {
        string first = Thumbprint(await StartAsync(Password));
        string[] privateKeys = [.. Directory.GetFiles(Path.Combine(_root, "private")).Select(Path.GetFileName)!];

        using OpcUaClient client = await StartAsync(new Secret("a new data key's password"));

        using CertificateEntryCollection held = client.Configuration.CertificateManager.SnapshotApplicationCertificates();
        Certificate made = held[0].Certificate;
        Assert.NotEqual(first, made.Thumbprint);
        Assert.True(made.HasPrivateKey);
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_root, "certs")), file => file.Contains(first, StringComparison.Ordinal));
        string aside = Assert.Single(Directory.GetDirectories(Path.Combine(_root, KeysOfAnotherPassword.Folder)));
        Assert.Equal(privateKeys.Order(), Directory.GetFiles(Path.Combine(aside, "private")).Select(Path.GetFileName).Order());
        Assert.Contains(Directory.GetFiles(Path.Combine(aside, "certs")), file => file.Contains(first, StringComparison.Ordinal));
        Assert.Equal(made.Thumbprint, Thumbprint(await StartAsync(new Secret("a new data key's password"))));
    }

    // Two password changes at the same second of the clock, as on a device
    // whose clock starts at the same time at every boot, set the keys aside
    // in two places, each holding its own: reusing the first place would
    // stop the start on a folder already there.
    [Fact]
    public void TwoPasswordChangesInOneSecond_SetAsideInTwoPlaces()
    {
        var at = new DateTime(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
        Directory.CreateDirectory(Path.Combine(_root, "private"));
        File.WriteAllText(Path.Combine(_root, "private", "first.pfx"), "first");
        string first = KeysOfAnotherPassword.SetAside(_root, new Secret("first"), at)!;
        Directory.CreateDirectory(Path.Combine(_root, "private"));
        File.WriteAllText(Path.Combine(_root, "private", "second.pfx"), "second");

        string second = KeysOfAnotherPassword.SetAside(_root, new Secret("second"), at)!;

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(Path.Combine(first, "private", "first.pfx")));
        Assert.True(File.Exists(Path.Combine(second, "private", "second.pfx")));
    }

    private Task<OpcUaClient> StartAsync(Secret password) => OpcUaClient.CreateAsync(new OpcUaClientOptions(_root), password, NullLoggerFactory.Instance, Ct);

    private const string Aes256Cbc = "2.16.840.1.101.3.4.1.42";
    private const string HmacSha256 = "1.2.840.113549.2.9";
    private const string Sha1 = "1.3.14.3.2.26";
    private const string TripleDes = "1.2.840.113549.1.12.1.3";

    private void AssertAllUnderAes256()
    {
        string[] keys = Directory.GetFiles(Path.Combine(_root, "private"));
        Assert.NotEmpty(keys);
        Assert.All(keys, key =>
        {
            Assert.EndsWith(".pfx", key, StringComparison.Ordinal);
            Assert.True(Names(key, Aes256Cbc));
            Assert.True(Names(key, HmacSha256));
            Assert.False(Names(key, TripleDes));
            Assert.False(Names(key, Sha1));
        });
    }

    // Whether a PKCS#12 names the algorithm: it does so in the clear.
    private static bool Names(string file, string algorithm)
    {
        var identifier = new AsnWriter(AsnEncodingRules.DER);
        identifier.WriteObjectIdentifier(algorithm);
        return File.ReadAllBytes(file).AsSpan().IndexOf(identifier.Encode()) >= 0;
    }

    private static string[] Thumbprints(OpcUaClient client)
    {
        using (client)
        {
            using CertificateEntryCollection held = client.Configuration.CertificateManager.SnapshotApplicationCertificates();
            Assert.All(held, entry => Assert.True(entry.Certificate.HasPrivateKey));
            return [.. held.Select(entry => entry.Certificate.Thumbprint)];
        }
    }

    private static string Thumbprint(OpcUaClient client)
    {
        using (client)
        {
            using CertificateEntryCollection held = client.Configuration.CertificateManager.SnapshotApplicationCertificates();
            return held[0].Certificate.Thumbprint;
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
