using CsCheck;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.Tests.Diagnostics;

public sealed class PlcTextTests
{
    // A database may wrap its messages over several lines; a panel field shows
    // the breaks as blanks or boxes, so they become ordinary spaces.
    [Fact]
    public void ForTag_FoldsLineBreaksAndRepeatedBlanksIntoOneSpace()
    {
        string text = PlcText.ForTag("Procedure failed:\r\n\tinvalid   object name", TestTypes.Prose.LastCharacter, 100);

        Assert.Equal("Procedure failed: invalid object name", text);
    }

    // A message never begins or ends with a blank, however the driver padded
    // it, so no character of a small tag is spent on padding.
    [Fact]
    public void ForTag_TrimsTheEdges()
    {
        Assert.Equal("Busy", PlcText.ForTag("  Busy \n", TestTypes.Note.LastCharacter, 100));
    }

    // A narrow tag keeps the characters its type holds, up to its last; any
    // other cannot be encoded and would reach the panel as noise, so it
    // becomes a question mark.
    [Fact]
    public void ForTag_NarrowTag_KeepsItsCharactersAndReplacesTheRest()
    {
        Assert.Equal("Per? ?", PlcText.ForTag("Però 中", TestTypes.Note.LastCharacter, 100));
    }

    // A narrow tag keeps its last character itself, and only the characters
    // after it become question marks: an off-by-one at that limit would
    // replace a character the tag holds, such as the one that ends Latin-1.
    [Fact]
    public void ForTag_TheLastCharacterTheTagHolds_IsKept()
    {
        Assert.Equal("\u00FF?", PlcText.ForTag("\u00FF\u0100", '\u00FF', 100));
    }

    // A wide tag holds UTF-16, so text in any script reaches it unchanged;
    // replacing characters there would destroy information the operator could
    // have read.
    [Fact]
    public void ForTag_WideTag_KeepsUnicode()
    {
        Assert.Equal("Però 中", PlcText.ForTag("Però 中", TestTypes.Prose.LastCharacter, 100));
    }

    // Text longer than the tag by even one character is cut to exactly the
    // tag's length and ends with an ellipsis, so the operator knows the rest
    // is in the log and the PLC never receives more than its tag can hold;
    // text exactly as long as the tag, or shorter, is left whole.
    [Theory]
    [InlineData(20, "The stored proced...")]
    [InlineData(34, "The stored procedure reported a...")]
    [InlineData(35, "The stored procedure reported an...")]
    [InlineData(36, "The stored procedure reported an...")]
    [InlineData(37, "The stored procedure reported an e...")]
    [InlineData(38, "The stored procedure reported an error")]
    [InlineData(39, "The stored procedure reported an error")]
    public void ForTag_TooLong_EndsWithTheTruncationMarker(int maxLength, string expected)
    {
        string text = PlcText.ForTag("The stored procedure reported an error", TestTypes.Note.LastCharacter, maxLength);

        Assert.Equal(expected, text);
        Assert.True(text.Length <= maxLength);
    }

    // A character past the Basic Multilingual Plane takes two UTF-16 units,
    // and a cut between them would hand the PLC half a character.
    [Theory]
    [InlineData(6, "ab...")]
    [InlineData(3, "ab")]
    public void ForTag_CutFallingInsideACharacter_LeavesTheWholeCharacterOut(int maxLength, string expected)
    {
        Assert.Equal(expected, PlcText.ForTag("ab\U0001F600cdef", TestTypes.Prose.LastCharacter, maxLength));
    }

    // In a tag no longer than the marker itself the text is simply cut,
    // because a marker would leave nothing of the message; one character more
    // and the marker appears after what is left of the text. A tag of length
    // zero gets nothing.
    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "T")]
    [InlineData(2, "Th")]
    [InlineData(3, "The")]
    [InlineData(4, "T...")]
    [InlineData(5, "Th...")]
    public void ForTag_TagTooSmallForAMarker_JustCuts(int maxLength, string expected)
    {
        Assert.Equal(expected, PlcText.ForTag("The stored procedure", TestTypes.Note.LastCharacter, maxLength));
    }

    // Text that fills the tag exactly, or leaves room to spare, is written
    // whole, with no marker, and the same text in a tag one character short
    // is cut. An off-by-one at the limit would cut a message that fits or
    // overrun a tag that does not.
    [Theory]
    [InlineData(4, "R...")]
    [InlineData(5, "Ready")]
    [InlineData(6, "Ready")]
    public void ForTag_FitsExactly_IsLeftAlone(int maxLength, string expected)
    {
        Assert.Equal(expected, PlcText.ForTag("Ready", TestTypes.Note.LastCharacter, maxLength));
    }

    // Whatever a driver or a database puts in a message - any script, emoji,
    // line breaks, control characters - what reaches the tag fits it, is one
    // line with no control character and no doubled blank, never splits a
    // character in two, and in a narrow tag holds only the characters
    // its type does. Checked on generated text rather than on a few examples.
    [Theory]
    [InlineData("Note")]
    [InlineData("Prose")]
    public void ForTag_AnyText_FitsTheTagAsOneCleanLine(string typeName)
    {
        PlcType type = TestTypes.Named(typeName)!;

        // A mix, so every kind of character turns up often: plain text, the
        // blanks and breaks messages are full of, control characters,
        // accented Latin, the rest of the basic plane, and characters
        // beyond it that take two UTF-16 units.
        Gen<string> text = Gen.OneOf(
                Gen.Int[0x20, 0x7E],
                Gen.OneOf(Gen.Const(' '), Gen.Const('\t'), Gen.Const('\n'), Gen.Const('\r'), Gen.Const('\u2003')).Select(c => (int)c),
                Gen.Int[0x00, 0x1F],
                Gen.Int[0xA0, 0xFF],
                Gen.Int[0x100, 0xD7FF],
                Gen.Int[0x10000, 0x10FFFF])
            .Select(char.ConvertFromUtf32)
            .Array[0, 300]
            .Select(string.Concat);

        Gen.Select(text, Gen.Int[0, 300]).Sample((input, maxLength) =>
        {
            string written = PlcText.ForTag(input, type.LastCharacter, maxLength);

            Assert.True(written.Length <= maxLength);
            Assert.DoesNotContain(written, char.IsControl);
            Assert.DoesNotContain("  ", written, StringComparison.Ordinal);
            Assert.Equal(written.Trim(), written);
            for (int i = 0; i < written.Length; i++)
            {
                Assert.False(char.IsHighSurrogate(written[i]) && (i + 1 == written.Length || !char.IsLowSurrogate(written[i + 1])));
                Assert.False(char.IsLowSurrogate(written[i]) && (i == 0 || !char.IsHighSurrogate(written[i - 1])));
            }

            Assert.All(written, c => Assert.True(c <= type.LastCharacter));
        }, iter: 500);
    }
}
