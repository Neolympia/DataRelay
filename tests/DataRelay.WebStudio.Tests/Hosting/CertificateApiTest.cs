using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The PLC certificates as the studio offers them, against the product as it
// runs, with the test protocol's certificates; a refused PLC is one the
// protocol parked as rejected, which the test does itself. The real stores
// are tried in the protocol's own tests.
public sealed class CertificateApiTest : IAsyncLifetime
{
    private StudioHost? _host;
    private HttpClient? _maintainer;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private HttpClient Maintainer => _maintainer ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync();
        _maintainer = await _host.SignedInAsync("Night shift", "a long enough secret", Role.Maintainer);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // Only whoever may manage certificates sees them or changes them - the
    // maintainer called at night to get a line connected and every step
    // above - and nobody without a session: trusting a PLC lets it exchange
    // data with the plant's database. DataRelay's own certificates are listed
    // to the same people, who have the PLCs trust them. Tried with a
    // maintainer, an operator, an auditor and no session.
    [Fact]
    public async Task OnlyWhoeverManagesCertificates_SeesOrChangesThem()
    {
        string thumbprint = Refuse("Line1");
        HttpClient operatorClient = await Host.SignedInAsync("Operator", "a long enough secret", Role.Operator);
        HttpClient auditor = await Host.SignedInAsync("Checker", "a long enough secret", Role.Auditor);

        foreach (HttpClient refused in new[] { operatorClient, auditor })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/certificates", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/certificates/own", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(refused, $"/api/certificates/{thumbprint}/trust")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.NewClient().GetAsync("/api/certificates", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.NewClient().GetAsync("/api/certificates/own", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Maintainer.GetAsync("/api/certificates", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Maintainer.GetAsync("/api/certificates/own", Ct)).StatusCode);
    }

    // DataRelay's own identity is listed with what each certificate is for:
    // every certificate the engine's protocols use, with the protocol and its
    // key type, and the HTTPS one it made for itself, with neither but with the
    // SHA-256 fingerprint of the file kept in the data folder; each with its
    // validity and not expired. With no HTTPS certificate made, none is listed.
    // Whoever sets up a PLC compares this fingerprint with the one the PLC
    // shows before trusting.
    [Fact]
    public async Task DataRelaysOwnCertificates_AreListedWithTheirUse()
    {
        JsonElement[] withoutHttps = [.. (await Maintainer.GetFromJsonAsync<JsonElement>("/api/certificates/own", Ct)).EnumerateArray()];
        Assert.NotEmpty(withoutHttps);
        Assert.All(withoutHttps, each =>
        {
            Assert.Equal(TestCatalog.Protocol.Label, each.GetProperty("protocol").GetString());
            Assert.False(string.IsNullOrEmpty(each.GetProperty("keyType").GetString()));
            Assert.Equal(64, each.GetProperty("sha256").GetString()!.Length);
            Assert.True(each.GetProperty("notBefore").GetDateTimeOffset() < each.GetProperty("notAfter").GetDateTimeOffset());
            Assert.False(each.GetProperty("expired").GetBoolean());
        });

        await using StudioHost https = await StudioHost.StartAsync(https: true);
        HttpClient maintainer = await https.SignedInAsync("Night shift", "a long enough secret", Role.Maintainer);
        JsonElement listed = Assert.Single(
            (await maintainer.GetFromJsonAsync<JsonElement>("/api/certificates/own", Ct)).EnumerateArray(),
            each => each.GetProperty("protocol").ValueKind == JsonValueKind.Null);
        using X509Certificate2 kept = SelfSignedCertificate.ReadKept(SelfSignedCertificate.FileIn(https.Data), https.Seal.PasswordFor(SelfSignedCertificate.KeyPasswordUse)!)!;
        Assert.Equal(kept.GetCertHashString(HashAlgorithmName.SHA256), listed.GetProperty("sha256").GetString());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("keyType").ValueKind);
        Assert.False(listed.GetProperty("expired").GetBoolean());
    }

    // Trusting, distrusting and discarding each leave an entry in the log
    // with who did it, the certificate's thumbprint as what was acted on and
    // its subject, and the reason when one was given: a blank reason is
    // recorded as none, a given one trimmed. The certificate ends where the
    // change says.
    [Fact]
    public async Task EachChange_IsRecordedWithWhoAndWhichCertificate()
    {
        string first = Refuse("Line1");
        string second = Refuse("Line2");

        await ChangeAsync(first, "trust", "  first start of line 1  ");
        Assert.Equal("Trusted", await StandingAsync(first));
        await ChangeAsync(first, "distrust", "   ");
        Assert.Equal("Rejected", await StandingAsync(first));
        await ChangeAsync(second, "discard", null);
        Assert.Null(await StandingAsync(second));

        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(Actor: "Night shift"), Ct);
        AuditEntry trusted = Assert.Single(entries, entry => entry.Action == AuditAction.CertificateTrusted);
        Assert.Equal(first, trusted.Target);
        Assert.Equal(ParkedCertificates.Subject("Line1"), trusted.Detail);
        Assert.Equal("first start of line 1", trusted.Reason);
        Assert.Null(Assert.Single(entries, entry => entry.Action == AuditAction.CertificateDistrusted).Reason);
        Assert.Equal(second, Assert.Single(entries, entry => entry.Action == AuditAction.CertificateDiscarded).Target);
    }

    // A change to a certificate that does not stand where the change expects
    // it - unknown, or trusted when asked to be trusted again - is refused as
    // not found with a code the page translates, and the log gets no entry:
    // it never records a change that was not made.
    [Fact]
    public async Task AChangeToACertificateNotWhereExpected_IsNotFound_AndNotRecorded()
    {
        string thumbprint = Refuse("Line1");
        await ChangeAsync(thumbprint, "trust", null);
        long before = await NewestSequenceAsync();

        foreach (string path in new[] { $"/api/certificates/{thumbprint}/trust", $"/api/certificates/{thumbprint}/discard", "/api/certificates/00/distrust" })
        {
            HttpResponseMessage response = await StudioHost.PostAsync(Maintainer, path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("certificate.notFound", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await NewestSequenceAsync());
    }

    // A reason longer than the log keeps - 1000 characters, as for station
    // changes - is refused with its limit, before anything changes or is
    // recorded; one of exactly 1000 goes through.
    [Fact]
    public async Task AReasonPastTheLimit_IsRefused_BeforeAnythingHappens()
    {
        string thumbprint = Refuse("Line1");
        long before = await NewestSequenceAsync();

        HttpResponseMessage response = await StudioHost.PostAsync(Maintainer, $"/api/certificates/{thumbprint}/trust", new { reason = new string('x', 1001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("certificate.reasonTooLong", refusal.GetProperty("code").GetString());
        Assert.Equal(1000, refusal.GetProperty("values").GetProperty("max").GetInt32());
        Assert.Equal("Rejected", await StandingAsync(thumbprint));
        Assert.Equal(before, await NewestSequenceAsync());

        await ChangeAsync(thumbprint, "trust", new string('x', 1000));
    }

    // Trusting a PLC's certificate has the stations that presented it try to
    // connect again at once, not at the end of a wait that grows to 30
    // seconds. Tried by trusting it while the station waits four seconds,
    // after attempts one and two seconds apart: the next comes well before.
    // Risk: whoever trusts a PLC to get a line connected waits without
    // knowing whether it worked.
    [Fact]
    public async Task TrustingACertificate_HasItsStationsTryAgainAtOnce()
    {
        var plcs = new CountedPlc();
        var certificates = new ParkedCertificates();
        PieceCatalog catalog = TestCatalog.With(protocol => new TestRunningProtocol(protocol, plcs, certificates));
        await using StudioHost host = await StudioHost.StartAsync(catalog: catalog);
        StationParseResult parsed = StationParser.Parse(TestStation.Config(), catalog);
        Station station = parsed.Station ?? throw new InvalidOperationException(string.Join("; ", parsed.Errors));
        string thumbprint = certificates.Park("Line1", [station.Name]);
        HttpClient maintainer = await host.SignedInAsync("Night shift", "a long enough secret", Role.Maintainer);
        host.Service<SealedSecrets>().Save(station.Database.Credential, TestCredential.Of(TestStation.Connection));
        await host.Service<StationSupervisor>().ApplyAsync(station, Ct);
        await Eventually.TrueAsync(() => plcs.Attempts == 3);

        var trusted = Stopwatch.StartNew();
        HttpResponseMessage response = await StudioHost.PostAsync(maintainer, $"/api/certificates/{thumbprint}/trust");
        await Eventually.TrueAsync(() => plcs.Attempts == 4);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(trusted.Elapsed < TimeSpan.FromSeconds(2), $"The station tried again only after {trusted.Elapsed}.");
    }

    // As the protocol parks a PLC it refused.
    private string Refuse(string name) => Host.Certificates.Park(name);

    private async Task ChangeAsync(string thumbprint, string change, string? reason)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Maintainer, $"/api/certificates/{thumbprint}/{change}", new { reason });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    // A PLC that never answers, counting the attempts to reach it.
    private sealed class CountedPlc : IPlcSessionFactory
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct)
        {
            Interlocked.Increment(ref _attempts);
            throw new TransactionException(new TransactionError(ErrorCode.PlcConnectFailed, "Switched off."));
        }
    }

    private async Task<string?> StandingAsync(string thumbprint)
    {
        JsonElement listed = await Maintainer.GetFromJsonAsync<JsonElement>("/api/certificates", Ct);
        return listed.EnumerateArray()
            .Where(certificate => certificate.GetProperty("thumbprint").GetString() == thumbprint)
            .Select(certificate => certificate.GetProperty("standing").GetString())
            .SingleOrDefault();
    }

    private async Task<long> NewestSequenceAsync() =>
        (await Host.Audit.FindAsync(new AuditQuery(Limit: 1), Ct)).Single().Sequence;
}
