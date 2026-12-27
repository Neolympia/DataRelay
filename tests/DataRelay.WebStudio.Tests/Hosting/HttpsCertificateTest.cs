using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Unlock;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class HttpsCertificateTest : IDisposable
{
    private static readonly SelfSignedCertificate.Names Plant = new(
        "line3-pc", ["localhost", "line3-pc"], [IPAddress.Loopback, IPAddress.Parse("10.0.5.12")]);

    private static readonly NetworkListening EveryInterface = new(new IPEndPoint(IPAddress.IPv6Any, NetworkListening.DefaultPort));

    private static readonly Secret Password = new("the data key's HTTPS password");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-https-").FullName;
    private readonly ManualClock _clock = new();

    private string File => Path.Combine(_directory, "https", "certificate.pfx");

    // The studio's own certificate is made with a private key, names this
    // machine's host and addresses, and is valid for server authentication. A
    // browser refuses one that does not name the address typed or is not
    // meant for servers.
    [Fact]
    public void OwnCertificate_NamesThisMachineAndIsForServers()
    {
        (X509Certificate2 certificate, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);
        using (certificate)
        {
            Assert.True(created);
            Assert.True(certificate.HasPrivateKey);
            Assert.True(Plant.CoveredBy(certificate));
            Assert.Contains(
                certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<Oid>(),
                oid => oid.Value == "1.3.6.1.5.5.7.3.1");
        }
    }

    // This machine is named by the lasting addresses of its adapters that
    // are up, besides loopback, tried with an IPv4 one and skipped on a
    // machine with none. A certificate made from names that left out the
    // address a browser on the plant network types would be refused by it.
    [Fact]
    public void ThisMachine_IsNamedByItsAddressesOnThePlantNetwork()
    {
        IPAddress? outward = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses
                .Select(unicast => unicast.Address)
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address)
                    && SelfSignedCertificate.Names.IsLasting(address, temporary: false, adapter.Name)))
            .FirstOrDefault();
        Assert.SkipWhen(outward is null, "This machine has no lasting IPv4 address outside loopback.");

        Assert.Contains(outward, SelfSignedCertificate.Names.OfThisMachine().Addresses);
    }

    // Asked for the network, the pages open a certificate to serve there;
    // not asked, none, and no error. Without one, pages asked for on the
    // network would never open there, and nobody at another computer could
    // unlock the key or put it back. Kept beside the tests that set
    // DATARELAY_HTTPS_CERT, which run one at a time with it.
    [Fact]
    public void OnTheNetwork_ThePagesOpenACertificate_OffItNone()
    {
        using HttpsCertificate? on = KeyPages.Parse("true", LocalListening.Default.Url, EveryInterface, out _)!.OpenCertificate(TimeProvider.System, out string? error);
        using HttpsCertificate? off = KeyPages.Parse(null, LocalListening.Default.Url, EveryInterface, out _)!.OpenCertificate(TimeProvider.System, out string? none);

        Assert.NotNull(on);
        Assert.Null(error);
        Assert.Null(off);
        Assert.Null(none);
    }

    // A locked start asked to serve its pages on the network, with a
    // certificate named in DATARELAY_HTTPS_CERT that will not open, is
    // refused with what is wrong with it. Started anyway, it would wait for
    // an unlock on pages nobody at another computer can reach. Kept beside
    // the tests that set DATARELAY_HTTPS_CERT, which run one at a time.
    [Fact]
    public async Task ALockedStart_WithAPlantCertificateThatWillNotOpen_IsRefused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_directory, CheapHashing.KeySlots, "Mario", new Secret("Mario's own long password"));
        string data = Path.Combine(_directory, "data");
        string missing = Path.Combine(_directory, "missing.pfx");
        KeyPages pages = KeyPages.Parse("true", LocalListening.Default.Url, new NetworkListening(new IPEndPoint(IPAddress.Loopback, 0)), out _)!;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(30));

        Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, missing);
        LockedStart.Outcome outcome;
        try
        {
            outcome = await LockedStart.RunAsync(new LockedStart.Place(seal, keeper, CheapHashing.Files, [], data), LocalChannel.Of(data), pages, owner: null, NullLogger.Instance, stop.Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, null);
        }

        Assert.Contains(missing, Assert.IsType<LockedStart.Outcome.Refused>(outcome).Why, StringComparison.Ordinal);
    }

    // A file nothing vouches for, its key and certificate in clear and no code
    // made under the password to check them by, is no certificate of
    // DataRelay's, however well it names this machine: a new one is made in
    // its place and it is not shown as the one kept. Such a file opens under
    // any password, so taken, whoever can write in the data folder would have
    // DataRelay serve a certificate whose key they hold.
    [Fact]
    public void ACertificateThePasswordDoesNotVouchFor_IsNotTaken()
    {
        SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate.Dispose();
        using X509Certificate2 own = SelfSignedCertificate.ReadKept(File, Password)!;
        System.IO.File.WriteAllBytes(File, UnvouchedLike(own));

        using X509Certificate2? kept = SelfSignedCertificate.ReadKept(File, Password);
        (X509Certificate2 served, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);
        using (served)
        {
            Assert.Null(kept);
            Assert.True(created);
        }
    }

    // With no file of its own yet, as before the studio first listens on the
    // network, there is no kept certificate to show, rather than an error:
    // the list of DataRelay's certificates would otherwise fail on every
    // installation that never opened the network.
    [Fact]
    public void OwnCertificate_NotMadeYet_IsNoneKept()
    {
        Assert.Null(SelfSignedCertificate.ReadKept(File, Password));
    }

    // DataRelay's own certificate is a server's, never an authority's: its
    // basic constraints say it signs no other certificate and its key usage
    // allows only digital signatures, both marked critical, while its one
    // use, server authentication, is not; it is valid from a day before it
    // was made to the end of its lifetime. An authority's certificate
    // trusted in a browser would let whoever holds its key pass for any
    // site, and one valid only from the moment it was made is refused by a
    // client whose clock runs a little behind.
    [Fact]
    public void OwnCertificate_IsAServersNotAnAuthoritys()
    {
        using X509Certificate2 certificate = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate;

        X509BasicConstraintsExtension constraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        X509KeyUsageExtension usage = certificate.Extensions.OfType<X509KeyUsageExtension>().Single();
        Assert.False(constraints.CertificateAuthority);
        Assert.True(constraints.Critical);
        Assert.Equal(X509KeyUsageFlags.DigitalSignature, usage.KeyUsages);
        Assert.True(usage.Critical);
        Assert.False(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().Critical);
        Assert.Equal(_clock.GetUtcNow().AddDays(-1).UtcDateTime, certificate.NotBefore.ToUniversalTime());
        Assert.Equal(_clock.GetUtcNow().Add(SelfSignedCertificate.Lifetime).UtcDateTime, certificate.NotAfter.ToUniversalTime());
    }

    // A certificate covers this machine only when its alternative names hold
    // every name and every IPv4 address the machine has: one with no alternative
    // names covers nothing, and one that names the addresses and the host
    // but not localhost is not enough. Taken as covering, a certificate that
    // misses a name would be kept while a browser refuses it there, and
    // DataRelay would never make one that does cover it.
    [Fact]
    public void ACertificate_CoversThisMachineOnlyWithEveryName()
    {
        using var key = ECDsa.Create();
        DateTimeOffset now = _clock.GetUtcNow();
        using X509Certificate2 unnamed = new CertificateRequest("CN=line3-pc", key, HashAlgorithmName.SHA256).CreateSelfSigned(now, now.AddDays(1));
        var some = new SubjectAlternativeNameBuilder();
        some.AddDnsName("line3-pc");
        foreach (IPAddress address in Plant.Addresses)
        {
            some.AddIpAddress(address);
        }

        var request = new CertificateRequest("CN=line3-pc", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(some.Build());
        using X509Certificate2 partly = request.CreateSelfSigned(now, now.AddDays(1));

        Assert.False(Plant.CoveredBy(unnamed));
        Assert.False(Plant.CoveredBy(partly));
    }

    // Each new certificate is another browser warning to click through, so
    // the one made is the one used from then on.
    [Fact]
    public void OwnCertificate_IsKeptAcrossRestarts()
    {
        (X509Certificate2 first, _) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);
        (X509Certificate2 again, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);

        Assert.False(created);
        Assert.Equal(first.Thumbprint, again.Thumbprint);
        first.Dispose();
        again.Dispose();
    }

    // A computer whose name has letters past ASCII keeps its certificate too,
    // although the certificate writes that name in DNS's own form. Risk: a
    // new certificate, a new fingerprint and a new browser warning at every
    // start.
    [Fact]
    public void OwnCertificate_OfAComputerWithAnAccentInItsName_IsKept()
    {
        SelfSignedCertificate.Names accented = Plant with { Host = "LINEÀ-1", Dns = ["localhost", "LINEÀ-1"] };
        SelfSignedCertificate.GetOrCreate(File, accented, Password, _clock).Certificate.Dispose();

        (X509Certificate2 again, bool created) = SelfSignedCertificate.GetOrCreate(File, accented, Password, _clock);
        again.Dispose();

        Assert.False(created);
    }

    // An IPv6 address this machine did not have makes no new certificate,
    // since any machine of the network can give it one by announcing a
    // prefix. Risk: whoever does so before each start teaching people to
    // accept a new certificate every time, theirs included.
    [Fact]
    public void OwnCertificate_IsKeptWhenTheMachineGetsANewIPv6Address()
    {
        SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate.Dispose();
        SelfSignedCertificate.Names announced = Plant with { Addresses = [.. Plant.Addresses, IPAddress.Parse("fd77:8516:1b5b:1bc0::12")] };

        (X509Certificate2 again, bool created) = SelfSignedCertificate.GetOrCreate(File, announced, Password, _clock);
        again.Dispose();

        Assert.False(created);
    }

    // The studio's own certificate is made again a while before it expires,
    // so browsers never meet an expired one; a new certificate means a new
    // fingerprint to check, which the log gives.
    [Fact]
    public void OwnCertificate_IsRenewedBeforeItExpires()
    {
        (X509Certificate2 first, _) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);
        _clock.Advance(SelfSignedCertificate.Lifetime - SelfSignedCertificate.RenewBefore);

        (X509Certificate2 renewed, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);

        Assert.True(created);
        Assert.NotEqual(first.Thumbprint, renewed.Thumbprint);
        first.Dispose();
        renewed.Dispose();
    }

    // A browser refuses a certificate that does not name the address it
    // typed, so a machine given a new IPv4 address gets a new certificate.
    [Fact]
    public void OwnCertificate_IsRenewedWhenTheMachineGetsANewAddress()
    {
        (X509Certificate2 first, _) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);
        SelfSignedCertificate.Names moved = Plant with { Addresses = [IPAddress.Loopback, IPAddress.Parse("10.0.9.40")] };

        (X509Certificate2 renewed, bool created) = SelfSignedCertificate.GetOrCreate(File, moved, Password, _clock);

        Assert.True(created);
        Assert.True(moved.CoveredBy(renewed));
        first.Dispose();
        renewed.Dispose();
    }

    // The full name the network gives is this machine's only when it is its
    // name with a domain after it, in characters a certificate takes. Risk:
    // whoever answers for the name on the network stopping the start with one
    // that is none, or having the certificate name a machine of theirs.
    [Theory]
    [InlineData("press-pc.plant.example", true)]
    [InlineData("PRESS-PC", true)]
    [InlineData("press-pc.xn--a.example", false)]
    [InlineData("press-pc..example", false)]
    [InlineData("press-pc.pl ant", false)]
    [InlineData("press-pc2.plant.example", false)]
    [InlineData("other.example", false)]
    public void AFullName_IsTakenOnlyWhenItIsThisMachines(string full, bool taken) =>
        Assert.Equal(taken, SelfSignedCertificate.Names.IsNameOf(full, "press-pc"));

    // Only an address that lasts is named in the certificate: an IPv6
    // temporary address, a link-local one or one of Hyper-V's Default Switch
    // changes on its own, and would make a new certificate, with a new
    // browser warning, at every start. A lasting address, fixed or from
    // DHCP, on a real or an external virtual adapter, is still named, and so
    // is one that only begins like a link-local one, 169 outside 169.254.
    [Theory]
    [InlineData("192.168.50.151", false, "Wi-Fi", true)]
    [InlineData("10.0.5.12", false, "vEthernet (External)", true)]
    [InlineData("fd77:8516:1b5b:1bc0:304d:b3f7:7c3c:6eda", false, "Wi-Fi", true)]
    [InlineData("fd77:8516:1b5b:1bc0:a443:a30a:aa75:51e7", true, "Wi-Fi", false)]
    [InlineData("169.254.57.82", false, "Ethernet 2", false)]
    [InlineData("169.10.0.1", false, "Ethernet 2", true)]
    [InlineData("fe80::1", false, "Wi-Fi", false)]
    [InlineData("172.22.80.1", false, "vEthernet (Default Switch)", false)]
    public void Address_IsNamedOnlyWhenItLasts(string address, bool temporary, string adapter, bool named)
    {
        Assert.Equal(named, SelfSignedCertificate.Names.IsLasting(IPAddress.Parse(address), temporary, adapter));
    }

    // DataRelay can always make its own certificate again, so a damaged one
    // must not keep the studio from starting.
    [Fact]
    public void OwnCertificate_Damaged_IsMadeAgain()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllBytes(File, [1, 2, 3]);

        (X509Certificate2 certificate, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);

        using (certificate)
        {
            Assert.True(created);
            Assert.True(certificate.HasPrivateKey);
        }
    }

    // The studio's own certificate file opens only with its password, so a
    // copy of the data folder does not carry a key that can pass for this
    // studio. Tried with none and with another password.
    [Fact]
    public void OwnCertificate_DoesNotOpenWithoutThePassword()
    {
        SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate.Dispose();

        Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(File, password: null));
        Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(File, "another password"));
    }

    // A certificate file the password cannot open is made again like a
    // missing one, instead of keeping the studio from starting: one written
    // under another data key's password, or a file from before the password,
    // written without one.
    [Theory]
    [InlineData("another data key")]
    [InlineData("file without a password")]
    public void OwnCertificate_ThePasswordCannotOpenIt_IsMadeAgain(string what)
    {
        string before;
        if (what == "another data key")
        {
            using X509Certificate2 first = SelfSignedCertificate.GetOrCreate(File, Plant, new Secret("another data key's password"), _clock).Certificate;
            before = first.Thumbprint;
        }
        else
        {
            using X509Certificate2 old = TestCertificates.Company();
            before = old.Thumbprint;
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllBytes(File, old.Export(X509ContentType.Pkcs12));
        }

        (X509Certificate2 certificate, bool created) = SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock);

        using (certificate)
        {
            Assert.True(created);
            Assert.True(certificate.HasPrivateKey);
            Assert.NotEqual(before, certificate.Thumbprint);
        }
    }

    // The studio's own certificate file holds its private key, so only the
    // account DataRelay runs as may read it.
    [Fact]
    public void OwnCertificate_IsReadableByItsOwnerOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not apply on Windows.");

        SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate.Dispose();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, System.IO.File.GetUnixFileMode(File));
        }
    }

    // A certificate the company provides as PFX is opened with the password
    // given for it.
    [Fact]
    public void ProvidedPfx_IsLoadedWithItsPassword()
    {
        using X509Certificate2 company = TestCertificates.Company();
        string pfx = Path.Combine(_directory, "company.pfx");
        System.IO.File.WriteAllBytes(pfx, company.Export(X509ContentType.Pkcs12, "the pfx password"));

        using X509Certificate2 loaded = HttpsCertificate.LoadProvided(pfx, keyFile: null, "the pfx password");

        Assert.Equal(company.Thumbprint, loaded.Thumbprint);
        Assert.True(loaded.HasPrivateKey);
    }

    // A certificate the company provides in PEM, with its key in a file of
    // its own, is loaded with the key, ready for TLS.
    [Fact]
    public void ProvidedPem_IsLoadedWithItsKeyFile()
    {
        using X509Certificate2 company = TestCertificates.Company();
        string certificate = Path.Combine(_directory, "company.crt");
        string key = Path.Combine(_directory, "company.key");
        System.IO.File.WriteAllText(certificate, company.ExportCertificatePem());
        System.IO.File.WriteAllText(key, company.GetECDsaPrivateKey()!.ExportPkcs8PrivateKeyPem());

        using X509Certificate2 withKey = HttpsCertificate.LoadProvided(certificate, key, password: null);
        using X509Certificate2 withoutKey = HttpsCertificate.LoadProvided(certificate, keyFile: null, password: null);

        Assert.Equal(company.Thumbprint, withKey.Thumbprint);
        Assert.True(withKey.HasPrivateKey);
        Assert.False(withoutKey.HasPrivateKey);
    }

    // A certificate the company provides in PEM with its key encrypted, in
    // the same file or in one of its own, is opened with the password given
    // for it, as a PFX is; a key file named blank, as by a variable set to
    // nothing, counts as none. Refused, a company that keeps its keys
    // encrypted would have to store one in clear on the machine to use it.
    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "  ")]
    [InlineData(true, null)]
    public void ProvidedPemWithAnEncryptedKey_IsLoadedWithItsPassword(bool keyApart, string? noKeyFile)
    {
        using X509Certificate2 company = TestCertificates.Company();
        string certificate = Path.Combine(_directory, "company.crt");
        string key = Path.Combine(_directory, "company.key");
        string encrypted = EncryptedKey(company, "the key's password");
        System.IO.File.WriteAllText(certificate, company.ExportCertificatePem() + (keyApart ? "" : "\n" + encrypted));
        if (keyApart)
        {
            System.IO.File.WriteAllText(key, encrypted);
        }

        using X509Certificate2 loaded = HttpsCertificate.LoadProvided(certificate, keyApart ? key : noKeyFile, "the key's password");

        Assert.Equal(company.Thumbprint, loaded.Thumbprint);
        Assert.True(loaded.HasPrivateKey);
    }

    private static string EncryptedKey(X509Certificate2 certificate, string password) =>
        certificate.GetECDsaPrivateKey()!.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000));

    // A certificate named in DATARELAY_HTTPS_CERT that cannot serve TLS (a
    // file that is not there, one that is not a certificate, a PEM certificate
    // without its key or with its key encrypted under another password than
    // the one given) gives an error and no certificate, which stops the
    // start, and DataRelay makes no certificate of its own in its place.
    // Falling back would hide an installation mistake behind a browser
    // warning nobody connects with it.
    [Theory]
    [InlineData("missing")]
    [InlineData("not a certificate")]
    [InlineData("pem without key")]
    [InlineData("pem with its key under another password")]
    public void ProvidedButUnusable_IsAnErrorAndNotReplaced(string what)
    {
        string named = Path.Combine(_directory, "company.crt");
        if (what == "not a certificate")
        {
            System.IO.File.WriteAllText(named, "not a certificate");
        }
        else if (what == "pem without key")
        {
            using X509Certificate2 company = TestCertificates.Company();
            System.IO.File.WriteAllText(named, company.ExportCertificatePem());
        }
        else if (what == "pem with its key under another password")
        {
            using X509Certificate2 company = TestCertificates.Company();
            System.IO.File.WriteAllText(named, company.ExportCertificatePem() + "\n" + EncryptedKey(company, "another password"));
        }

        string? error;
        HttpsCertificate? loaded;
        Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, named);
        Environment.SetEnvironmentVariable(HttpsCertificate.PasswordVariable, "the key's password");
        try
        {
            loaded = HttpsCertificate.Load(_directory, Password, _clock, out error);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, null);
            Environment.SetEnvironmentVariable(HttpsCertificate.PasswordVariable, null);
        }

        Assert.Null(loaded);
        Assert.Contains(HttpsCertificate.CertificateVariable, error, StringComparison.Ordinal);
        Assert.False(System.IO.File.Exists(File));
    }

    // When DataRelay's own certificate cannot be read or kept, one made for
    // this start alone serves and the log says why, with its own warning:
    // tried with a file where its folder should be. Risk: a full disk that
    // stops every station over a certificate the page alone needs, or a new
    // fingerprint at every start with nobody told the reason.
    [Fact]
    public void AnOwnCertificateThatCannotBeKept_IsMadeForThisStartAlone()
    {
        System.IO.File.WriteAllText(Path.GetDirectoryName(File)!, "not a folder");

        using HttpsCertificate? loaded = HttpsCertificate.Load(_directory, Password, _clock, out string? error);

        Assert.Null(error);
        Assert.Equal((false, true), (loaded!.Provided, loaded.Created));
        Assert.NotNull(loaded.NotKept);
        var logger = new RecordingLogger();
        StartupReport.WriteNetwork(logger, LocalListening.Default.Url, new HttpsEndpoint(new NetworkListening(new IPEndPoint(IPAddress.Loopback, NetworkListening.DefaultPort)), loaded), _clock);
        Assert.Equal([6033], logger.Events);
        Assert.Contains(loaded.NotKept, Assert.Single(logger.Messages), StringComparison.Ordinal);
    }

    // DataRelay's own certificate is never taken for the plant's, nor the
    // plant's for one DataRelay made. Without the variable the studio's own
    // is not provided, and made at the first start only, and the pages of a
    // shut data key make one for the start; with it, both take the plant's,
    // provided and never made. Provided is what asks browsers to insist on
    // HTTPS (HSTS), which under a certificate nobody trusts would leave no
    // way past the warning; made is what has the log give a new fingerprint
    // to compare with the browser's.
    [Fact]
    public void OwnAndProvided_AreToldApart()
    {
        using HttpsCertificate? first = HttpsCertificate.Load(_directory, Password, _clock, out _);
        using HttpsCertificate? again = HttpsCertificate.Load(_directory, Password, _clock, out _);
        using HttpsCertificate? forTheStart = HttpsCertificate.ForKeyPages(_clock, out _);
        using X509Certificate2 company = TestCertificates.Company();
        string pfx = Path.Combine(_directory, "company.pfx");
        System.IO.File.WriteAllBytes(pfx, company.Export(X509ContentType.Pkcs12, "the pfx password"));
        HttpsCertificate? plants;
        HttpsCertificate? plantsForTheStart;
        Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, pfx);
        Environment.SetEnvironmentVariable(HttpsCertificate.PasswordVariable, "the pfx password");
        try
        {
            plants = HttpsCertificate.Load(_directory, Password, _clock, out _);
            plantsForTheStart = HttpsCertificate.ForKeyPages(_clock, out _);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HttpsCertificate.CertificateVariable, null);
            Environment.SetEnvironmentVariable(HttpsCertificate.PasswordVariable, null);
        }

        using (plants)
        using (plantsForTheStart)
        {
            Assert.Equal((false, true), (first!.Provided, first.Created));
            Assert.Equal((false, false), (again!.Provided, again.Created));
            Assert.Equal((false, true), (forTheStart!.Provided, forTheStart.Created));
            Assert.Equal((true, false), (plants!.Provided, plants.Created));
            Assert.Equal((true, false), (plantsForTheStart!.Provided, plantsForTheStart.Created));
        }
    }

    // While the plant's certificate is in use, the one DataRelay made earlier
    // and left in the data folder is not listed as DataRelay's own, while
    // without it the same file is. Listing it would show a certificate no
    // browser sees as the studio's identity.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OwnFile_IsNotListedWhileThePlantProvidesOne(bool plantProvides)
    {
        SelfSignedCertificate.GetOrCreate(File, Plant, Password, _clock).Certificate.Dispose();

        using X509Certificate2? read = new OwnHttpsCertificateFile(_directory, plantProvides, Password).Read();

        Assert.Equal(plantProvides, read is null);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // Another certificate for the same names, with a key of whoever makes it.
    private static byte[] UnvouchedLike(X509Certificate2 own)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(own.SubjectName, key, HashAlgorithmName.SHA256);
        foreach (X509Extension extension in own.Extensions)
        {
            request.CertificateExtensions.Add(extension);
        }

        using X509Certificate2 made = request.CreateSelfSigned(own.NotBefore, own.NotAfter);
        var pair = new Pkcs9LocalKeyId([1]);
        var contents = new Pkcs12SafeContents();
        contents.AddCertificate(made).Attributes.Add(pair);
        contents.AddKeyUnencrypted(key).Attributes.Add(pair);
        var file = new Pkcs12Builder();
        file.AddSafeContentsUnencrypted(contents);
        file.SealWithoutIntegrity();
        return file.Encode();
    }
}
