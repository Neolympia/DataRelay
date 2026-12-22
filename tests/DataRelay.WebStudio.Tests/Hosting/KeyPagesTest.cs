using System.Net;
using System.Security.Cryptography.X509Certificates;
using DataRelay.WebStudio.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class KeyPagesTest
{
    private static readonly NetworkListening Listening = new(new IPEndPoint(IPAddress.IPv6Any, NetworkListening.DefaultPort));

    // Missing, blank or "false", the pages of a locked or lost key stay off
    // the network, whether or not the studio listens there: a service whose
    // desk is at the machine would otherwise open them by being given an
    // address for the studio.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    [InlineData(" FALSE ")]
    public void NotAsked_ThePagesStayOffTheNetwork(string? text)
    {
        KeyPages? pages = KeyPages.Parse(text, LocalListening.Default.Url, Listening, out string? error);

        Assert.Null(error);
        Assert.False(pages!.OnNetwork);
        Assert.Equal(LocalListening.Default.Url, pages.LocalUrl);
    }

    // "true" puts them where the studio listens on the network; it stops the
    // start when the studio listens nowhere there, and so does a value that
    // is neither true nor false. Either half understood would leave the pages
    // unreachable where whoever installs expects them, or open them where
    // nobody meant.
    [Fact]
    public void Asked_ThePagesGoWhereTheStudioListens_OrTheStartStops()
    {
        Assert.Equal(Listening, KeyPages.Parse("True", LocalListening.Default.Url, Listening, out _)!.Network);

        Assert.Null(KeyPages.Parse("true", LocalListening.Default.Url, listening: null, out string? nowhere));
        Assert.Contains(NetworkListening.Variable, nowhere, StringComparison.Ordinal);
        Assert.Null(KeyPages.Parse("yes", LocalListening.Default.Url, Listening, out string? unclear));
        Assert.Contains(KeyPages.Variable, unclear, StringComparison.Ordinal);
    }

    // Asked for the network and given a certificate, the pages are served
    // where the studio listens, under that certificate; not asked, or with
    // no certificate, nowhere outside this computer. Either half lost leaves
    // the pages open where nobody asked for them, or missing where whoever
    // installs expects them.
    [Fact]
    public void ThePagesGoOnTheNetwork_OnlyAskedAndWithACertificate()
    {
        using HttpsCertificate certificate = HttpsCertificate.Temporary(TimeProvider.System);
        KeyPages asked = KeyPages.Parse("true", LocalListening.Default.Url, Listening, out _)!;
        KeyPages notAsked = KeyPages.Parse(null, LocalListening.Default.Url, Listening, out _)!;

        Assert.Equal(new HttpsEndpoint(Listening, certificate), asked.On(certificate, NullLogger.Instance));
        Assert.Null(asked.On(null, NullLogger.Instance));
        Assert.Null(notAsked.On(certificate, NullLogger.Instance));
    }

    // The certificate made for the pages while the data key is shut carries
    // its private key, names this machine, and is another at each start:
    // DataRelay's own opens only under the data key, and one kept from start
    // to start would have to lie in clear, letting whoever reads the folder
    // pass for this machine.
    [Fact]
    public void TheTemporaryCertificate_HoldsItsKey_AndIsNewAtEachStart()
    {
        SelfSignedCertificate.Names names = SelfSignedCertificate.Names.OfThisMachine();
        using X509Certificate2 first = SelfSignedCertificate.CreateTemporary(names, TimeProvider.System);
        using X509Certificate2 second = SelfSignedCertificate.CreateTemporary(names, TimeProvider.System);

        Assert.True(first.HasPrivateKey);
        Assert.True(names.CoveredBy(first));
        Assert.NotEqual(first.Thumbprint, second.Thumbprint);
    }
}
