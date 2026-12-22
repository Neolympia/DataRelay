using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

public sealed class SecretTests
{
    // A secret never shows in a log line, a message or an interpolated
    // string: printing it gives three asterisks, and only a deliberate Reveal
    // gives the value.
    [Fact]
    public void ToString_NeverRevealsTheValue()
    {
        var secret = new Secret("hunter2");

        Assert.Equal("***", secret.ToString());
        Assert.Equal("***", $"{secret}");
        Assert.Equal("hunter2", secret.Reveal());
    }

    // A secret cannot be empty or absent: an unset credential must read as
    // missing, never as a blank secret that would be used as a connection
    // string.
    [Fact]
    public void Constructor_RejectsEmptyValue()
    {
        Assert.Throws<ArgumentException>(() => new Secret(""));
        Assert.Throws<ArgumentNullException>(() => new Secret(null!));
    }
}
