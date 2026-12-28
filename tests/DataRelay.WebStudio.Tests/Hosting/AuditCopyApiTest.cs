using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DataRelay.Engine.Hosting;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Tests.AuditCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The destination of the audit log's copy as the studio offers it, on the
// product as it runs, and the copy actually starting from what was saved.
public sealed class AuditCopyApiTest : IAsyncLifetime
{
    private const string Password = "a long enough secret";

    private StudioHost Host { get; set; } = null!;

    private HttpClient Admin { get; set; } = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Host = await StudioHost.StartAsync();
        Admin = await Host.SignedInAsync("Accounts", Password, Role.Owner);
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    // Only an owner changes where the log is copied; the auditor, who has to
    // know how far to trust the log, and the administrator see it; nobody
    // else does, nor anyone without a session. Tried with every other role.
    // An administrator who could stop the copy would stop what the auditor
    // checks them against.
    [Fact]
    public async Task OnlyAnOwner_ChangesTheCopy_AndTheAuditorAndTheAdministratorSeeIt()
    {
        foreach (Role role in new[] { Role.Observer, Role.Operator, Role.Maintainer, Role.Integrator })
        {
            HttpClient other = await Host.SignedInAsync(role.ToString(), Password, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/audit-copy", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(other, new { host = "syslog.plant", port = 6514 })).StatusCode);
        }

        foreach (Role role in new[] { Role.Auditor, Role.Administrator })
        {
            HttpClient reader = await Host.SignedInAsync(role.ToString(), Password, role);
            Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/audit-copy", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(reader, new { host = "syslog.plant", port = 6514 })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, new { host = "syslog.plant", port = 6514 })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.NewClient().GetAsync("/api/audit-copy", Ct)).StatusCode);
    }

    // A change without the studio's own header is refused like every other,
    // so a form on a hostile site cannot redirect the copy through an
    // administrator's browser.
    [Fact]
    public async Task AChangeWithoutTheStudiosHeader_IsRefused()
    {
        using HttpResponseMessage response = await Host.ForeignPageOf(Admin).PutAsJsonAsync("/api/audit-copy", new { host = "syslog.plant", port = 6514 }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(Host.Service<AuditCopySettings>().Current);
    }

    // A destination that could not work is refused with its reason, and the
    // one in place stays: an empty host or one with a space, the ports just
    // outside the range and a missing one, text that holds no certificate.
    [Theory]
    [InlineData("", 6514, null, "auditCopy.host")]
    [InlineData("syslog plant", 6514, null, "auditCopy.host")]
    [InlineData("syslog.plant", 0, null, "auditCopy.port")]
    [InlineData("syslog.plant", 65536, null, "auditCopy.port")]
    [InlineData("syslog.plant", null, null, "auditCopy.port")]
    [InlineData("syslog.plant", 6514, "not a certificate", "auditCopy.certificate")]
    public async Task ADestinationThatCannotWork_IsRefused(string host, int? port, string? certificates, string code)
    {
        using HttpResponseMessage response = await PutAsync(Admin, new { host, port, trustedCertificates = certificates });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Null(Host.Service<AuditCopySettings>().Current);
    }

    // A private key beside the certificate is refused with a code of its own,
    // and nothing is kept; what else the text holds is left out, so the
    // destination shown, and the one kept, have the certificates alone, and the
    // same destination given again is no change. A target kept with a key from
    // before is shown without it. Tried with a server's own file, a comment
    // around the certificate, and a key already kept. Risk: the syslog server's
    // key read by every auditor and every key that may see where the log is
    // copied, who could then stand in for that server.
    [Fact]
    public async Task APrivateKeyBesideTheCertificate_IsRefused_AndNeverShown()
    {
        await using var server = new SyslogListener();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string certificate = server.CertificatePem;
        string together = $"{certificate}\n{key.ExportPkcs8PrivateKeyPem()}\n";
        AuditCopySettings settings = Host.Service<AuditCopySettings>();

        using HttpResponseMessage refused = await PutAsync(Admin, new { host = "localhost", port = server.Port, trustedCertificates = together });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("auditCopy.privateKey", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Null(settings.Current);

        using HttpResponseMessage saved = await PutAsync(Admin, new { host = "localhost", port = server.Port, trustedCertificates = $"password: hunter2\n{certificate}\nend" });
        Assert.Equal(certificate, settings.Current!.TrustedCertificates);
        Task change = settings.NextChange;
        using HttpResponseMessage again = await PutAsync(Admin, new { host = "localhost", port = server.Port, trustedCertificates = await ShownAsync() });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.False(change.IsCompleted);

        settings.Save(new AuditCopyTarget("localhost", server.Port, together));
        Assert.Equal(certificate, await ShownAsync());

        async Task<string?> ShownAsync()
        {
            using JsonDocument view = JsonDocument.Parse(await Admin.GetStringAsync("/api/audit-copy", Ct));
            return view.RootElement.GetProperty("trustedCertificates").GetString();
        }
    }

    // A host longer than the 253 characters DNS allows is refused: it would
    // pass a name check and then throw when connecting, every time the
    // service starts.
    [Fact]
    public async Task AHostLongerThanDnsAllows_IsRefused()
    {
        using HttpResponseMessage response = await PutAsync(Admin, new { host = new string('a', 254), port = 6514 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("auditCopy.host", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // A host at the longest length DNS allows and ports at both ends of the
    // range are accepted: the limits are inclusive, since a name of exactly 253
    // characters and port 1 or 65535 are real destinations. Tried with a host of
    // 253 characters in labels of at most 63, and ports 1 and 65535. The
    // risk: a destination that works refused because the check is one too
    // strict.
    [Theory]
    [InlineData(253, 6514)]
    [InlineData(9, 1)]
    [InlineData(9, 65535)]
    public async Task ADestinationAtTheEdgeOfTheLimits_IsAccepted(int hostLength, int port)
    {
        using HttpResponseMessage response = await PutAsync(Admin, new { host = HostOfLength(hostLength), port });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(port, Host.Service<AuditCopySettings>().Current!.Port);
    }

    // A trusted certificate left empty or blank means the machine's own
    // authorities, as if it had been left out: it is saved as no certificate
    // and shown as none, and not refused as text without a certificate. Tried
    // with an empty text and one of spaces. The risk: a form whose empty field
    // refuses a destination that only wanted the machine's authorities.
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ABlankCertificateText_MeansTheMachinesAuthorities(string text)
    {
        using HttpResponseMessage response = await PutAsync(Admin, new { host = "localhost", port = 6514, trustedCertificates = text });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(Host.Service<AuditCopySettings>().Current!.TrustedCertificates);
        using JsonDocument view = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.False(view.RootElement.TryGetProperty("trustedCertificates", out JsonElement shown) && shown.ValueKind != JsonValueKind.Null);
    }

    // With no destination set the view still lists the fingerprints, as an
    // empty list and not as a missing one, so whoever reads it never has to
    // tell the two apart. Tried with a fresh installation.
    [Fact]
    public async Task WithNoDestination_TheFingerprintsAreAnEmptyList()
    {
        using JsonDocument view = JsonDocument.Parse(await Admin.GetStringAsync("/api/audit-copy", Ct));

        JsonElement fingerprints = view.RootElement.GetProperty("fingerprints");
        Assert.Equal(JsonValueKind.Array, fingerprints.ValueKind);
        Assert.Equal(0, fingerprints.GetArrayLength());
    }

    // The entry recording a change of the destination names the destination
    // the copy is going to: the new one when it is set or changed, and the one
    // being left when it is stopped, since that is the one nothing is copied to
    // any more. Tried with a destination set, changed to another and stopped.
    // The risk: an entry with no target, or with the old one, in the log that
    // answers where the plant's audit trail went.
    [Fact]
    public async Task TheEntryOfAChange_NamesTheNewDestination_AndOnStopTheOneLeft()
    {
        await using var first = new SyslogListener();
        await using var second = new SyslogListener();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, new { host = "localhost", port = first.Port, trustedCertificates = first.CertificatePem })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, new { host = "localhost", port = second.Port, trustedCertificates = second.CertificatePem })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Admin)).StatusCode);

        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyChanged), Ct);
        Assert.Equal(
            [$"localhost:{second.Port}", $"localhost:{second.Port}", $"localhost:{first.Port}"],
            entries.Select(entry => entry.Target));
    }

    // Stopping the copy reaches the server being left: whoever reads the copy
    // sees who ended it, instead of a copy that simply goes quiet. Tried by
    // stopping right after the copy started.
    [Fact]
    public async Task StoppingTheCopy_IsToldToTheServerBeingLeft()
    {
        await using var server = new SyslogListener();
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, new { host = "localhost", port = server.Port, trustedCertificates = server.CertificatePem })).StatusCode);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (!server.Lines.Any(line => line.Contains(nameof(AuditAction.AuditCopyChanged), StringComparison.Ordinal)))
        {
            await Task.Delay(10, limit.Token);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Admin)).StatusCode);

        while (server.Lines.Count(line => line.Contains(nameof(AuditAction.AuditCopyChanged), StringComparison.Ordinal)) < 2)
        {
            await Task.Delay(10, limit.Token);
        }
    }

    // Setting, changing and removing the destination each leave an entry with
    // who did it and the values before and after, and saving the same values
    // again leaves none: this setting decides whether the log is copied at
    // all, and an entry for nothing would bury the ones that matter.
    [Fact]
    public async Task EveryChangeOfTheDestination_IsRecorded()
    {
        await using var server = new SyslogListener();
        var body = new { host = "localhost", port = server.Port, trustedCertificates = server.CertificatePem };

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(Admin, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Admin)).StatusCode);

        IReadOnlyList<AuditEntry> entries = await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyChanged), Ct);
        Assert.Equal(2, entries.Count);

        AuditEntry removed = entries[0];
        AuditEntry set = entries[1];
        Assert.Equal("Accounts", set.Actor.Name);
        AuditChange destination = Assert.Single(set.Changes!, change => change.Field == "destination");
        Assert.Null(destination.Before);
        Assert.Equal($"localhost:{server.Port}", destination.After);
        Assert.NotNull(Assert.Single(set.Changes!, change => change.Field == "trustedCertificates").After);
        Assert.Null(Assert.Single(removed.Changes!, change => change.Field == "destination").After);
    }

    // Changes asked at once are made one after the other, each entry saying
    // what the one before it left. Tried with twenty destinations set
    // together. Risk: a log that says the copy went somewhere it no longer
    // did, or that misses a destination it had for a while.
    [Fact]
    public async Task ChangesAskedAtOnce_LeaveEntriesThatFollowEachOther()
    {
        HttpResponseMessage[] saved = await Task.WhenAll(Enumerable.Range(1, 20).Select(port => PutAsync(Admin, new { host = "syslog.invalid", port })));
        Assert.All(saved, each => Assert.Equal(HttpStatusCode.OK, each.StatusCode));

        AuditChange[] changes = [.. (await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.AuditCopyChanged), Ct))
            .OrderBy(entry => entry.Sequence)
            .Select(entry => Assert.Single(entry.Changes!, change => change.Field == "destination"))];

        Assert.Equal(20, changes.Length);
        Assert.Equal(changes[..^1].Select(change => change.After), changes[1..].Select(change => change.Before));
    }

    // What was saved takes effect while the product runs and survives a new
    // read of the settings, and the page is told how the copy is going. The
    // risk: a setting that looks saved while nothing leaves the machine.
    [Fact]
    public async Task ASavedDestination_StartsTheCopy_AndIsReported()
    {
        await using var server = new SyslogListener();
        using HttpResponseMessage saved = await PutAsync(Admin, new { host = " localhost ", port = server.Port, trustedCertificates = server.CertificatePem });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (!server.Lines.Any(line => line.Contains(nameof(AuditAction.AuditCopyChanged), StringComparison.Ordinal)))
        {
            await Task.Delay(10, limit.Token);
        }

        using JsonDocument view = JsonDocument.Parse(await Admin.GetStringAsync("/api/audit-copy", Ct));
        Assert.Equal("localhost", view.RootElement.GetProperty("host").GetString());
        Assert.Equal(1, view.RootElement.GetProperty("fingerprints").GetArrayLength());
        Assert.Equal("Copying", view.RootElement.GetProperty("status").GetProperty("state").GetString());

        AuditCopyTarget? again = new AuditCopySettings(AuditCopySetup.FolderIn(Host.Data, Host.Service<EngineStartup>().Seal)).Current;
        Assert.Equal(Host.Service<AuditCopySettings>().Current, again);
    }

    // A name of labels of at most 63 characters, as DNS wants them.
    private static string HostOfLength(int length) =>
        string.Concat(Enumerable.Range(1, length).Select(position => position % 64 == 0 ? '.' : 'a'));

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/audit-copy") { Content = JsonContent.Create(body) };
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/audit-copy");
        return await client.SendAsync(request, Ct);
    }
}
