using DataRelay.WebStudio.Commands;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

public sealed class PipedLineTest
{
    // A line piped in is read without the byte order mark Windows PowerShell
    // 5.1 puts first on a UTF-8 console, and otherwise exactly as sent: one
    // mark in the middle, spaces at either end and an empty line stay, and
    // nothing piped is nothing. Risk: a piped password that never matches, or
    // a connection string refused as malformed, on that console only.
    [Theory]
    [InlineData("\uFEFFServer=plc;Database=Line1\r\n", "Server=plc;Database=Line1")]
    [InlineData("Server=plc;Database=Line1\n", "Server=plc;Database=Line1")]
    [InlineData("\uFEFF s3cret \n", " s3cret ")]
    [InlineData("pass\uFEFFword\n", "pass\uFEFFword")]
    [InlineData("\n", "")]
    [InlineData("\uFEFF\n", "")]
    public void Read_DropsOnlyALeadingByteOrderMark(string piped, string expected)
    {
        Assert.Equal(expected, PipedLine.Read(new StringReader(piped)));
    }

    // Nothing piped in reads as no line at all, so a command can tell it
    // from an empty one. Risk: a closed input taken as an empty secret.
    [Fact]
    public void Read_OfNothing_IsNoLine()
    {
        Assert.Null(PipedLine.Read(new StringReader("")));
    }
}
