using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for the PLCs' certificates and DataRelay's own,
// against the real studio over its local channel.
public sealed class CertificateCommandsTest
{
    private const string Integrator = "Ivo";
    private const string Password = "Ivo's long enough secret";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A PLC's certificate is listed with its thumbprint, trusted with a
    // reason, distrusted, then discarded, each change through the route,
    // which records it; DataRelay's own are listed with their fingerprint.
    // Without these a PLC reached only over a terminal could never be
    // trusted, nor a PLC replaced be shut out.
    [Fact]
    public async Task APlcsCertificate_IsListed_Trusted_Distrusted_AndDiscarded()
    {
        await using StudioHost host = await IntegratorAsync();
        string thumbprint = host.Certificates.Park("Line3");

        Run listed = await RunAsync(host, ["certificates", "list", "--account", Integrator], Password);
        Run trusted = await RunAsync(host, ["certificates", "trust", thumbprint, "--reason", "checked on the panel", "--account", Integrator], Password);
        CertificateStanding afterTrust = Assert.Single(await host.Certificates.ListAsync(Ct)).Standing;
        Run distrusted = await RunAsync(host, ["certificates", "distrust", thumbprint, "--reason", "PLC replaced", "--account", Integrator], Password);
        CertificateStanding afterDistrust = Assert.Single(await host.Certificates.ListAsync(Ct)).Standing;
        Run discarded = await RunAsync(host, ["certificates", "discard", thumbprint, "--account", Integrator], Password);
        Run own = await RunAsync(host, ["certificates", "own", "--account", Integrator], Password);

        Assert.Contains($"{thumbprint}  Rejected  CN=Line3 PLC", listed.Out, StringComparison.Ordinal);
        Assert.All(new[] { trusted, distrusted, discarded }, run => Assert.Equal(ExitCode.Done, run.Exit));
        Assert.Equal((CertificateStanding.Trusted, CertificateStanding.Rejected), (afterTrust, afterDistrust));
        Assert.Empty(await host.Certificates.ListAsync(Ct));
        Assert.Contains(StudioHost.OwnCertificate.Sha256, own.Out, StringComparison.Ordinal);
    }

    // The list of PLC certificates says, for each, which stations presented
    // it and, when an authority of its chain has no revocation list here,
    // that it is refused even once trusted; a certificate with neither says
    // neither. The list of DataRelay's own gives each certificate PLCs trust
    // with its key type, and the one browsers see as HTTPS. Risk: whoever
    // checks a certificate against a PLC's panel would not know which PLC
    // presented it, nor why a trusted one is still refused, and could not
    // tell which of DataRelay's own certificates to hand to the PLCs. Tried
    // with a certificate presented by two stations and lacking a list, one
    // presented by none, and a studio that also serves HTTPS.
    [Fact]
    public async Task TheLists_SayWhoPresentedACertificate_WhyItIsRefused_AndWhichAreOwn()
    {
        await using StudioHost host = await IntegratorAsync(https: true);
        string refused = host.Certificates.Park("Line4", ["line1", "line2"], revocationListMissing: true);
        string plain = host.Certificates.Park("Line5");

        Run listed = await RunAsync(host, ["certificates", "list", "--account", Integrator], Password);
        Run own = await RunAsync(host, ["certificates", "own", "--account", Integrator], Password);

        string[] lines = listed.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        string[] ofRefused = [.. lines.Skip(Array.FindIndex(lines, line => line.StartsWith(refused, StringComparison.Ordinal)) + 1).Take(4)];
        Assert.Contains("  presented by line1, line2", ofRefused, StringComparer.Ordinal);
        Assert.Contains("  refused even once trusted: an authority of its chain has no revocation list here", ofRefused, StringComparer.Ordinal);
        Assert.Equal(1, lines.Count(line => line.StartsWith("  presented by", StringComparison.Ordinal)));
        Assert.Equal(1, lines.Count(line => line.StartsWith("  refused even once trusted", StringComparison.Ordinal)));
        Assert.StartsWith(plain, lines.Single(line => line.StartsWith(plain, StringComparison.Ordinal)), StringComparison.Ordinal);
        string[] ownLines = own.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(ownLines, line => line.StartsWith("PLCs, RSA  CN=DataRelay  valid to ", StringComparison.Ordinal));
        Assert.Single(ownLines, line => line.StartsWith("HTTPS  ", StringComparison.Ordinal));
        Assert.Equal(2, ownLines.Count(line => line.StartsWith("  SHA-256 ", StringComparison.Ordinal)));
    }

    private static async Task<StudioHost> IntegratorAsync(bool https = false)
    {
        StudioHost host = await StudioHost.StartAsync(https: https);
        await host.AdminAsync();
        await host.SignedInAsync(Integrator, Password, Role.Integrator);
        return host;
    }
}
