using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class LocalListeningTest
{
    // When the variable is missing or blank, the studio answers at
    // http://localhost:5100, where the guides and the service's settings send
    // people. Otherwise an installation that sets nothing would move.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NothingSet_AnswersOnTheDefaultPort(string? text)
    {
        LocalListening? local = LocalListening.Parse(text, out string? error);

        Assert.Null(error);
        Assert.Equal("http://localhost:5100", local!.Url);
    }

    // A port number, with or without spaces around it, from 1 up to the
    // highest a port can be, is the port the studio answers on, still on
    // localhost. Otherwise a machine where another program holds 5100 has no
    // studio.
    [Theory]
    [InlineData("6100", 6100)]
    [InlineData("1", 1)]
    [InlineData(" 6100 ", 6100)]
    [InlineData("65535", 65535)]
    public void APort_IsWhereTheStudioAnswers(string text, int port)
    {
        LocalListening? local = LocalListening.Parse(text, out _);

        Assert.Equal(port, local!.Port);
        Assert.Equal($"http://localhost:{port}", local.Url);
    }

    // Anything but a port from 1 to 65535 stops the start, an address too:
    // plain HTTP reaches other computers through no variable. A value guessed
    // at would put the studio where nobody looks for it, or on the network.
    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("+6100")]
    [InlineData("localhost:6100")]
    [InlineData("0.0.0.0:6100")]
    public void AnythingButAPort_StopsTheStart(string text)
    {
        Assert.Null(LocalListening.Parse(text, out string? error));
        Assert.StartsWith(LocalListening.Variable, error, StringComparison.Ordinal);
    }
}
