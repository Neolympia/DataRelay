using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Tests.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Dispatch;

// The certificates of every protocol, as the certificates page sees them.
public sealed class ProtocolCertificatesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The certificates page lists the PLC certificates of every protocol that
    // keeps some, and a change goes to the protocol that holds the
    // certificate, the others not asked once it is found; a thumbprint no
    // protocol holds is answered false. A protocol left out of the list would
    // hide a PLC that waits to be trusted.
    [Fact]
    public async Task Certificates_AreThoseOfEveryProtocol_AndAChangeGoesWhereOneIsKept()
    {
        PlcCertificate first = Certificate("AA");
        PlcCertificate second = Certificate("BB");
        var kept = new KeptCertificates(first);
        var others = new KeptCertificates(second);
        var certificates = new ProtocolCertificates(new PlcProtocols(
        [
            new TestRunningProtocol(TestCatalog.Protocol, new FakePlcSessionFactory(), kept),
            new TestRunningProtocol(None, new FakePlcSessionFactory()),
            new TestRunningProtocol(Other, new FakePlcSessionFactory(), others)
        ]));

        Assert.Equal([first, second], await certificates.ListAsync(Ct));
        Assert.True(await certificates.TrustAsync("AA", Ct));
        Assert.True(await certificates.DiscardAsync("BB", Ct));
        Assert.False(await certificates.DistrustAsync("CC", Ct));
        Assert.Equal(["AA", "BB", "CC"], kept.Asked);
        Assert.Equal(["BB", "CC"], others.Asked);
    }

    private static PlcCertificate Certificate(string thumbprint) =>
        new(thumbprint, thumbprint, $"CN={thumbprint}", "CN=Authority", null, DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue, CertificateStanding.Rejected, false, []);

    // The engine's own certificates are those of every protocol that has
    // some, one after the other, each with the protocol that keeps it: one
    // left out would be a certificate no PLC is told to trust, and its PLCs
    // would refuse the engine; one given another protocol would send whoever
    // installs it to the wrong PLC.
    [Fact]
    public void OwnCertificates_AreThoseOfEveryProtocol_EachWithItsProtocol()
    {
        OwnCertificate first = Own("AA");
        OwnCertificate second = Own("BB");
        var own = new ProtocolOwnCertificates(new PlcProtocols(
        [
            new TestRunningProtocol(TestCatalog.Protocol, new FakePlcSessionFactory(), own: new KeptOwnCertificates(first)),
            new TestRunningProtocol(None, new FakePlcSessionFactory()),
            new TestRunningProtocol(Other, new FakePlcSessionFactory(), own: new KeptOwnCertificates(second))
        ]));

        Assert.Equal([new ProtocolOwnCertificate(TestCatalog.Protocol, first), new ProtocolOwnCertificate(Other, second)], own.List());
    }

    private static readonly TestProtocol None = new("none");

    private static readonly TestProtocol Other = new("other");

    private static OwnCertificate Own(string thumbprint) =>
        new(thumbprint, thumbprint, $"CN={thumbprint}", "RsaSha256", DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue);
}
