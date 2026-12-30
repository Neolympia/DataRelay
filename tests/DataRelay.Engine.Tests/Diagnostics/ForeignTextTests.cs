using DataRelay.Engine.Diagnostics;
using Xunit;

namespace DataRelay.Engine.Tests.Diagnostics;

public sealed class ForeignTextTests
{
    // A text shown in a message is cut to 80 characters, with three dots, and
    // never inside a character of two UTF-16 units; one of 80 stays whole.
    // Cut inside one, the message would reach the PLC and the log with half a
    // character in it; uncut, a long packet would fill both.
    [Fact]
    public void ATextInAMessage_IsCutAtEighty_NeverInsideACharacter()
    {
        Assert.Equal(new string('a', 80), ForeignText.Abridged(new string('a', 80)));
        Assert.Equal(new string('a', 80) + "...", ForeignText.Abridged(new string('a', 81)));
        Assert.Equal(new string('a', 79) + "...", ForeignText.Abridged(new string('a', 79) + "😀b"));
    }
}
