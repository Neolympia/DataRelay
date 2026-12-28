using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Opc.Ua.Security.Certificates;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// The operator's say over PLC certificates, on the SDK's real directory
// stores and its real validator: no PLC is needed, since a refused PLC only
// ever leaves its certificate, and the authorities that came with it, in the
// rejected store. The validator parks what it refuses too, in the
// background, so a test lets it finish, or looks at the stores before it
// refuses anything.
public sealed class PlcCertificateStoresTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayCertificates", Guid.NewGuid().ToString("N"));
    private readonly List<Certificate> _made = [];
    private OpcUaClient _client = null!;
    private PlcCertificateStores _stores = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await OpcUaClient.CreateAsync(new OpcUaClientOptions(_root), new Secret("the engine's key password"), NullLoggerFactory.Instance, Ct);
        _stores = new PlcCertificateStores(_client, NullLogger<PlcCertificateStores>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        _stores.Dispose();
        _client.Dispose();
        foreach (Certificate certificate in _made)
        {
            certificate.Dispose();
        }

        // A certificate file just written can stay open for a moment, in the
        // SDK parking a refused certificate after the call that started it or
        // in another process such as an antivirus; under a full test run that
        // moment can outlast the test. The folder is only this test's scratch
        // space, so deleting it is tried again for a few seconds.
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (Directory.Exists(_root))
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
            }
        }
    }

    // A refused PLC is listed as rejected with both fingerprints, SHA-1 and
    // SHA-256, and its application URI, so an operator can compare it with
    // the PLC's own panel whichever one that shows; an authority that came
    // with a PLC's certificate is not listed on its own, or trusting it by
    // mistake would trust every PLC it signs. A self-signed PLC never misses
    // a revocation list, one issued by an authority without a list does.
    // Tried with a self-signed PLC and one issued by an authority.
    [Fact]
    public async Task List_ShowsEachRefusedPlc_ButNotTheAuthoritiesThatCameWithIt()
    {
        Certificate alone = Plc("Line1");
        Certificate authority = Authority("Plant CA");
        Certificate issued = Plc("Line2", authority);
        await RefuseAsync(alone);
        await RefuseAsync(issued, authority);

        IReadOnlyList<PlcCertificate> listed = await _stores.ListAsync(Ct);

        Assert.Equal(2, listed.Count);
        Assert.All(listed, certificate => Assert.Equal(CertificateStanding.Rejected, certificate.Standing));
        PlcCertificate line1 = Assert.Single(listed, certificate => certificate.Thumbprint == alone.Thumbprint);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(alone.RawData)), line1.Sha256);
        Assert.Equal("urn:plc:Line1", line1.ApplicationUri);
        Assert.False(line1.RevocationListMissing);
        Assert.True(Assert.Single(listed, certificate => certificate.Thumbprint == issued.Thumbprint).RevocationListMissing);
        Assert.DoesNotContain(listed, certificate => certificate.Thumbprint == authority.Thumbprint);
    }

    // A PLC issued under an intermediate authority misses a revocation list
    // until every authority of its chain has one: the intermediate's for the
    // PLC, the root's for the intermediate, while a self-signed root needs
    // none; neither authority is listed on its own. Tried with the two lists
    // added one at a time. Risk: a PLC shown as having its lists while the
    // validator still refuses it for the list of an authority higher up, or
    // an intermediate authority listed, and trusted by mistake.
    [Fact]
    public async Task AnIssuedPlc_MissesARevocationList_UntilEveryAuthorityOfItsChainHasOne()
    {
        Certificate root = Authority("Plant CA");
        Certificate line = Authority("Line CA", root);
        Certificate plc = Plc("Line1", line);
        await RefuseAsync(plc, line, root);
        Assert.True(Assert.Single(await _stores.ListAsync(Ct)).RevocationListMissing);

        using (ICertificateStore issuers = _client.Configuration.SecurityConfiguration.TrustedIssuerCertificates.OpenStore(_client.Telemetry))
        {
            await issuers.AddAsync(Keep(Certificate.FromRawData(root.RawData)), ct: Ct);
            await issuers.AddAsync(Keep(Certificate.FromRawData(line.RawData)), ct: Ct);
            await issuers.AddCRLAsync(EmptyListOf(line), Ct);
        }

        Assert.True(Assert.Single(await _stores.ListAsync(Ct)).RevocationListMissing);

        using (ICertificateStore issuers = _client.Configuration.SecurityConfiguration.TrustedIssuerCertificates.OpenStore(_client.Telemetry))
        {
            await issuers.AddCRLAsync(EmptyListOf(root), Ct);
        }

        PlcCertificate listed = Assert.Single(await _stores.ListAsync(Ct));
        Assert.Equal(plc.Thumbprint, listed.Thumbprint);
        Assert.False(listed.RevocationListMissing);
    }

    // Trusting a refused PLC moves it to trusted and the running validator
    // accepts it from then on, with no restart: the station's next attempt
    // connects. Refused before, accepted after, so the test sees the change.
    [Fact]
    public async Task Trust_LetsTheValidatorAcceptThePlc_WithoutARestart()
    {
        Certificate plc = Plc("Line1");
        Assert.False((await ValidateAsync(plc)).IsValid);
        await ParkedByTheValidatorAsync(plc);

        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));

        Assert.True((await ValidateAsync(plc)).IsValid);
        PlcCertificate listed = Assert.Single(await _stores.ListAsync(Ct));
        Assert.Equal(CertificateStanding.Trusted, listed.Standing);
        Assert.Empty(await ReadAsync(_client.Rejected));
    }

    // Trusting a PLC an authority issued trusts that PLC only: the authority
    // goes to the issuer store, which checks the chain and trusts nothing,
    // and another PLC the same authority signed stays refused. Otherwise one
    // click would let in every PLC the company ever certifies. Until the
    // authority's revocation list is in the PKI the trusted PLC is still
    // refused, and listed as missing it, since nobody could tell whether the
    // authority has withdrawn it; an empty list is enough, one past its next
    // update counts as none. Refused that way,
    // it is still listed once, as trusted, though the stack parks it again.
    [Fact]
    public async Task Trust_IssuedPlc_TrustsThatPlcOnly_OnceItsAuthorityHasARevocationList()
    {
        Certificate authority = Authority("Plant CA");
        Certificate plc = Plc("Line1", authority);
        Certificate sibling = Plc("Line2", authority);
        await RefuseAsync(plc, authority);

        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));

        SecurityConfiguration security = _client.Configuration.SecurityConfiguration;
        Assert.Equal([plc.Thumbprint], (await ReadAsync(security.TrustedPeerCertificates)).Select(certificate => certificate.Thumbprint));
        Assert.Equal([authority.Thumbprint], (await ReadAsync(security.TrustedIssuerCertificates)).Select(certificate => certificate.Thumbprint));
        Assert.Empty(await ReadAsync(_client.Rejected));
        Assert.True(Assert.Single(await _stores.ListAsync(Ct)).RevocationListMissing);
        Assert.Equal(StatusCodes.BadCertificateRevocationUnknown, (await ValidateAsync(plc)).StatusCode);

        using (ICertificateStore issuers = security.TrustedIssuerCertificates.OpenStore(_client.Telemetry))
        {
            await issuers.AddCRLAsync(EmptyListOf(authority, DateTime.UtcNow.AddDays(-1)), Ct);
        }

        Assert.True(Assert.Single(await _stores.ListAsync(Ct)).RevocationListMissing);

        using (ICertificateStore issuers = security.TrustedIssuerCertificates.OpenStore(_client.Telemetry))
        {
            await issuers.AddCRLAsync(EmptyListOf(authority), Ct);
        }

        Assert.False(Assert.Single(await _stores.ListAsync(Ct)).RevocationListMissing);
        Assert.True((await ValidateAsync(plc)).IsValid);
        Assert.False((await ValidateAsync(sibling)).IsValid);
    }

    // Taking trust away puts the PLC back among the rejected, the validator
    // refuses it at once although it had already accepted it, and every
    // session open with that certificate is ended while sessions with other
    // PLCs stay: a PLC nobody trusts any more must not stay connected.
    [Fact]
    public async Task Distrust_RefusesThePlcAgain_AndEndsItsOpenSessions()
    {
        Certificate plc = Plc("Line1");
        Certificate other = Plc("Line2");
        await RefuseAsync(plc);
        await RefuseAsync(other);
        await _stores.TrustAsync(plc.Thumbprint, Ct);
        await _stores.TrustAsync(other.Thumbprint, Ct);
        Assert.True((await ValidateAsync(plc)).IsValid);
        var withPlc = new TaskCompletionSource();
        var withOther = new TaskCompletionSource();
        _client.Use.Opened(plc.Thumbprint, withPlc.Task, () => withPlc.TrySetResult());
        _client.Use.Opened(other.Thumbprint, withOther.Task, () => withOther.TrySetResult());

        Assert.True(await _stores.DistrustAsync(plc.Thumbprint, Ct));

        // Listed as rejected at once, before the validator has refused
        // anything and parked the certificate there itself.
        Assert.Equal(CertificateStanding.Rejected, Assert.Single(await _stores.ListAsync(Ct), certificate => certificate.Thumbprint == plc.Thumbprint).Standing);
        Assert.False((await ValidateAsync(plc)).IsValid);
        Assert.True(withPlc.Task.IsCompleted);
        Assert.False(withOther.Task.IsCompleted);
        IReadOnlyList<PlcCertificate> listed = await _stores.ListAsync(Ct);
        Assert.Equal(CertificateStanding.Rejected, Assert.Single(listed, certificate => certificate.Thumbprint == plc.Thumbprint).Standing);
        Assert.Equal(CertificateStanding.Trusted, Assert.Single(listed, certificate => certificate.Thumbprint == other.Thumbprint).Standing);
    }

    // Trust that could not be taken away is an error, never a PLC said to be
    // distrusted. Tried with the certificate's file held open, which only
    // Windows then refuses to delete. Risk: a person who reads that the PLC
    // is out while it connects again at the next attempt.
    [Fact]
    public async Task Distrust_ThatCouldNotDeleteTheCertificate_Fails()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Only Windows refuses to delete a file that is open.");
        Certificate plc = Plc("Line1");
        await RefuseAsync(plc);
        await _stores.TrustAsync(plc.Thumbprint, Ct);
        string file = Assert.Single(Directory.GetFiles(Path.Combine(_root, "trusted", "certs")));

        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => _stores.DistrustAsync(plc.Thumbprint, Ct));
        }

        Assert.True(await _stores.DistrustAsync(plc.Thumbprint, Ct));
    }

    // Discarding a refused PLC removes it with the authorities that came
    // with it, unless another refused PLC still needs one of them to be
    // trusted later. Tried with two PLCs of one authority, discarding one and
    // then the other.
    [Fact]
    public async Task Discard_RemovesThePlc_AndOnlyTheAuthoritiesNothingElseNeeds()
    {
        Certificate authority = Authority("Plant CA");
        Certificate first = Plc("Line1", authority);
        Certificate second = Plc("Line2", authority);
        await RefuseAsync(first, authority);
        await RefuseAsync(second, authority);
        CertificateStoreIdentifier rejected = _client.Rejected;

        Assert.True(await _stores.DiscardAsync(first.Thumbprint, Ct));
        Assert.Equal(
            new[] { second.Thumbprint, authority.Thumbprint }.Order(),
            (await ReadAsync(rejected)).Select(certificate => certificate.Thumbprint).Order());

        Assert.True(await _stores.DiscardAsync(second.Thumbprint, Ct));
        Assert.Empty(await ReadAsync(rejected));
    }

    // A thumbprint that stands nowhere the call expects - unknown, an
    // authority, a trusted PLC asked to be trusted or discarded, a rejected
    // one asked to be distrusted - answers false and changes no store, so a
    // stale page or a typed address cannot move a certificate it did not
    // mean to.
    [Fact]
    public async Task Calls_OnACertificateNotWhereTheyExpectIt_ChangeNothing()
    {
        Certificate authority = Authority("Plant CA");
        Certificate refused = Plc("Line1", authority);
        Certificate trusted = Plc("Line2");
        await RefuseAsync(refused, authority);
        await RefuseAsync(trusted);
        await _stores.TrustAsync(trusted.Thumbprint, Ct);
        string before = await DescribeStoresAsync();

        Assert.False(await _stores.TrustAsync("00", Ct));
        Assert.False(await _stores.DistrustAsync("00", Ct));
        Assert.False(await _stores.DiscardAsync("00", Ct));
        Assert.False(await _stores.TrustAsync(authority.Thumbprint, Ct));
        Assert.False(await _stores.DiscardAsync(authority.Thumbprint, Ct));
        Assert.False(await _stores.TrustAsync(trusted.Thumbprint, Ct));
        Assert.False(await _stores.DiscardAsync(trusted.Thumbprint, Ct));
        Assert.False(await _stores.DistrustAsync(refused.Thumbprint, Ct));

        Assert.Equal(before, await DescribeStoresAsync());
    }

    // A revocation list put into issuer/crl by hand - by a script renewing it,
    // with no studio involved - is honoured at the next connection, without a
    // restart, although the validator keeps the trust stores in memory.
    // Risk: from the day the old list expires, every PLC its authority
    // issued refused until somebody restarts the service. Tried with the
    // list written by a store of its own on the same folder, after a refusal
    // for want of it.
    [Fact]
    public async Task RevocationList_CopiedInByHand_IsHonouredWithoutARestart()
    {
        Certificate authority = Authority("Plant CA");
        Certificate plc = Plc("Line1", authority);
        await RefuseAsync(plc, authority);
        await _stores.TrustAsync(plc.Thumbprint, Ct);
        Assert.False((await ValidateAsync(plc)).IsValid);

        var byHand = new CertificateStoreIdentifier(_client.Configuration.SecurityConfiguration.TrustedIssuerCertificates.StorePath!, CertificateStoreType.Directory);
        using (ICertificateStore issuers = byHand.OpenStore(_client.Telemetry))
        {
            await issuers.AddCRLAsync(EmptyListOf(authority), Ct);
        }

        Assert.True((await ValidateAsync(plc)).IsValid);
    }

    // An authority is the issuer of a certificate only when its key signed
    // it: a false one with the same name is neither kept beside the real one
    // when the PLC is trusted nor able to hide another certificate. Tried
    // with two authorities of one name, the false one first in the store.
    // Risk: whoever answers at a PLC's address putting an authority of theirs
    // where chains are checked.
    [Fact]
    public async Task AnAuthorityOfTheSameName_ThatDidNotSign_IsNotTheIssuer()
    {
        Certificate forged = Authority("Plant CA");
        Certificate authority = Authority("Plant CA");
        Certificate plc = Plc("Line1", authority);
        await RefuseAsync(forged);
        await RefuseAsync(plc, authority);

        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));

        using CertificateCollection issuers = await ReadAsync(_client.Configuration.SecurityConfiguration.TrustedIssuerCertificates);
        Assert.Equal(authority.Thumbprint, Assert.Single(issuers).Thumbprint);
    }

    // A certificate somebody else made around an authority's public key never
    // takes the authority's place: beside a root none is kept, whether it says
    // it issued itself or names another issuer. Tried with two false ones and
    // the true one, all of them in the store. Risk: whoever answers at a PLC's
    // address, once, keeping the true PLC refused after a person has trusted
    // it, since its chain no longer closes.
    [Theory]
    [InlineData("Plant CA")]
    [InlineData("Another CA")]
    public async Task ACertificateMadeAroundARootsKey_IsNotKept(string issuer)
    {
        Certificate root = Authority("Plant CA");
        Certificate plc = Plc("Line1", root);
        await RefuseAsync(Around(root, issuer), Around(root, issuer), plc, root);

        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));

        using CertificateCollection kept = await ReadAsync(_client.Configuration.SecurityConfiguration.TrustedIssuerCertificates);
        Assert.Equal(root.Thumbprint, Assert.Single(kept).Thumbprint);
    }

    // Beside an authority under a root, which nothing in the store tells from
    // a false one around its key, the true one is kept all the same, with the
    // root above it. Risk: the false one taken for it, and the true PLC
    // refused after a person has trusted it.
    [Fact]
    public async Task ACertificateMadeAroundAnAuthoritysKey_DoesNotTakeItsPlace()
    {
        Certificate root = Authority("Plant CA");
        Certificate line = Authority("Line CA", root);
        Certificate plc = Plc("Line1", line);
        await RefuseAsync(Around(line, "Another CA"), Around(line, "Another CA"), plc, line, root);

        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));

        using CertificateCollection kept = await ReadAsync(_client.Configuration.SecurityConfiguration.TrustedIssuerCertificates);
        Assert.Contains(kept, certificate => certificate.Thumbprint == line.Thumbprint);
        Assert.Contains(kept, certificate => certificate.Thumbprint == root.Thumbprint);
    }

    // An authority left alone among the rejected, its PLC gone from there
    // before it, is not listed and cannot be trusted as a PLC. Risk: one
    // click on a line that looks like a PLC trusting every PLC that authority
    // ever signs.
    [Fact]
    public async Task AnAuthorityAlone_IsNeitherListedNorTrusted()
    {
        Certificate authority = Authority("Plant CA");
        await RefuseAsync(authority);

        Assert.Empty(await _stores.ListAsync(Ct));
        Assert.False(await _stores.TrustAsync(authority.Thumbprint, Ct));
    }

    // A certificate whose extensions do not decode is listed without what
    // they would say, and holds back neither the others nor its own
    // discarding. Tried with a subject alternative name and basic constraints
    // of one stray byte. Risk: one server on the network, trusted by nobody,
    // stopping every decision about every PLC.
    [Fact]
    public async Task ACertificateThatDoesNotDecode_HoldsBackNoOther()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Broken PLC", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509Extension("2.5.29.17", [0x30], critical: false));
        request.CertificateExtensions.Add(new X509Extension("2.5.29.19", [0x30], critical: false));
        using X509Certificate2 made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        Certificate broken = Keep(Certificate.FromRawData(made.RawData));
        Certificate plc = Plc("Line1");
        await RefuseAsync(broken);
        await RefuseAsync(plc);

        IReadOnlyList<PlcCertificate> listed = await _stores.ListAsync(Ct);

        Assert.Equal(2, listed.Count);
        Assert.Null(Assert.Single(listed, certificate => certificate.Thumbprint == broken.Thumbprint).ApplicationUri);
        Assert.True(await _stores.TrustAsync(plc.Thumbprint, Ct));
        Assert.True(await _stores.DiscardAsync(broken.Thumbprint, Ct));
    }

    // What an authority publishes when it has withdrawn nothing, valid for a
    // month unless told otherwise.
    private static X509CRL EmptyListOf(Certificate authority, DateTime? nextUpdate = null) =>
        new(CrlBuilder.Create(authority.SubjectName)
            .SetThisUpdate(DateTime.UtcNow.AddDays(-30))
            .SetNextUpdate(nextUpdate ?? DateTime.UtcNow.AddDays(30))
            .CreateForRSA(authority));

    private Certificate Plc(string name, Certificate? issuer = null)
    {
        var builder = DefaultCertificateFactory.Instance.CreateApplicationCertificate($"urn:plc:{name}", name, $"CN={name} PLC", ["localhost"]);
        return Keep(issuer is null ? builder.CreateForRSA() : builder.SetIssuer(issuer).CreateForRSA());
    }

    private Certificate Authority(string name, Certificate? issuer = null)
    {
        var builder = DefaultCertificateFactory.Instance.CreateCertificate($"CN={name}").SetCAConstraint(-1);
        return Keep(issuer is null ? builder.CreateForRSA() : builder.SetIssuer(issuer).CreateForRSA());
    }

    // The authority's name and public key, signed by a key that is not its.
    private Certificate Around(Certificate authority, string issuer)
    {
        using X509Certificate2 real = X509CertificateLoader.LoadCertificate(authority.RawData);
        using RSA itsKey = real.GetRSAPublicKey()!;
        using var another = RSA.Create(2048);
        var request = new CertificateRequest(real.SubjectName, itsKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        using X509Certificate2 made = request.Create(
            new X500DistinguishedName($"CN={issuer}"),
            X509SignatureGenerator.CreateForRSA(another, RSASignaturePadding.Pkcs1),
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30),
            RandomNumberGenerator.GetBytes(8));
        return Keep(Certificate.FromRawData(made.RawData));
    }

    private Certificate Keep(Certificate certificate)
    {
        _made.Add(certificate);
        return certificate;
    }

    // As the engine parks a refused PLC: its certificate and the chain it
    // sent, without private keys.
    private async Task RefuseAsync(Certificate plc, params Certificate[] chain)
    {
        using CertificateCollection sent = [.. new[] { plc }.Concat(chain).Select(certificate => Keep(Certificate.FromRawData(certificate.RawData)))];
        using ICertificateStore store = _client.Rejected.OpenStore(_client.Telemetry);
        await store.AddRejectedAsync(sent, _client.Configuration.SecurityConfiguration.MaxRejectedCertificates, Ct);
    }

    private async Task ParkedByTheValidatorAsync(Certificate plc)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!(await ReadAsync(_client.Rejected)).Any(certificate => certificate.Thumbprint == plc.Thumbprint))
        {
            Assert.True(DateTime.UtcNow < deadline, "The validator did not park the refused certificate in time.");
            await Task.Delay(10, Ct);
        }
    }

    private async Task<Opc.Ua.CertificateValidationResult> ValidateAsync(Certificate certificate)
    {
        using var presented = Certificate.FromRawData(certificate.RawData);
        return await _client.Configuration.CertificateManager.ValidateAsync(presented, ct: Ct);
    }

    private async Task<CertificateCollection> ReadAsync(CertificateStoreIdentifier identifier)
    {
        using ICertificateStore store = identifier.OpenStore(_client.Telemetry);
        CertificateCollection read = await store.EnumerateAsync(Ct);
        _made.AddRange(read);
        return read;
    }

    private async Task<string> DescribeStoresAsync()
    {
        SecurityConfiguration security = _client.Configuration.SecurityConfiguration;
        List<string> lines = [];
        foreach (CertificateStoreIdentifier store in new CertificateStoreIdentifier[]
            { security.TrustedPeerCertificates, security.TrustedIssuerCertificates, _client.Rejected })
        {
            lines.Add($"{store.StorePath}: {string.Join(",", (await ReadAsync(store)).Select(certificate => certificate.Thumbprint).Order())}");
        }

        return string.Join("\n", lines);
    }
}
