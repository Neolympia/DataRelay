using DataRelay.Engine.Logs;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

public sealed class VisibleTextTests
{
    // A character that acts on a terminal or a log without being seen (a
    // control, one that turns the reading order round, one without width, a
    // line's end of any kind) is written as its code, and everything else
    // stays as it is, accents and emoji included. Risk: a station's name or a
    // certificate's subject hiding a line, or making one up, on the screen of
    // whoever reads it.
    [Theory]
    [InlineData("Linea è 工程 🏭", "Linea è 工程 🏭")]
    [InlineData("a\u001b[2Jb", "a\\u001B[2Jb")]
    [InlineData("a\u009b1Ab", "a\\u009B1Ab")]
    [InlineData("a\r\n#9\tb", "a\\r\\n#9\\tb")]
    [InlineData("a\u202eb\u2066c", "a\\u202Eb\\u2066c")]
    [InlineData("a\u200bb\u2028c", "a\\u200Bb\\u2028c")]
    [InlineData("a\U000e0041b", "a\\U000E0041b")]
    public void AValue_ShowsWhatWouldActUnseen(string text, string shown) =>
        Assert.Equal(shown, VisibleText.Of(text));

    // Text made of lines keeps their ends and its tabs, and nothing else that
    // acts unseen: a carriage return that ends no line is written as its code.
    // Risk: a station's text shown on one line, or an escape in it reaching
    // the terminal, or a line written over by what follows it.
    [Fact]
    public void Lines_KeepTheirEndsAndTabs_AndNothingElse() =>
        Assert.Equal("a\r\n\tb\\u001B[1A\n\\rc\\r", VisibleText.Lines("a\r\n\tb\u001b[1A\n\rc\r"));
}
