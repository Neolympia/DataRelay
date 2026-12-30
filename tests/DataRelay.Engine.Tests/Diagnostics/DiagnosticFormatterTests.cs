using System.Collections;
using System.Globalization;
using System.Resources;
using DataRelay.Engine.Diagnostics;
using Xunit;

namespace DataRelay.Engine.Tests.Diagnostics;

public sealed class DiagnosticFormatterTests
{
    // What the panel shows starts with the code, then the sentence, then the
    // driver's own detail, so the part a short tag gives up first is the one
    // that matters least.
    [Fact]
    public void Format_LeadsWithTheCodeThenTheSentenceThenTheDetail()
    {
        string message = Format(ErrorCode.ProcedureFailed, "Deadlock victim");

        Assert.Equal("E20001 The stored procedure reported an error. Deadlock victim", message);
    }

    // Nobody should ever see this, but a code invented in a later version and
    // read back by an older engine must still produce a sentence.
    [Fact]
    public void Format_CodeWithNoText_StillSaysSomething()
    {
        string message = Format((ErrorCode)20099, "Something new");

        Assert.Equal("E20099 Unspecified engine error. Something new", message);
    }

    public static TheoryData<ErrorCode> SentCodes()
    {
        return new TheoryData<ErrorCode>(Enum.GetValues<ErrorCode>().Where(code => code != ErrorCode.None));
    }

    // Every error code the engine can send (every value of the enum but
    // None, which means no error) has a sentence of its own, and the
    // driver's detail always closes the message. The codes are read from the
    // enum itself, so a code added without text cannot slip past a list
    // nobody updated and reach the PLC as the generic fallback, telling the
    // operator nothing.
    [Theory]
    [MemberData(nameof(SentCodes))]
    public void Format_EveryCodeHasItsOwnText(ErrorCode code)
    {
        const string detail = "Detail here";
        string message = Format(code, detail);

        Assert.DoesNotContain("Unspecified engine error", message, StringComparison.Ordinal);
        Assert.EndsWith(detail, message, StringComparison.Ordinal);
    }

    // Every sentence in the resources belongs to an error code the engine
    // can send (every value of the enum but None), or is the fallback for a
    // code without one. A sentence left behind by a code removed or renamed
    // is never written to a PLC, yet still reads as part of the contract.
    [Fact]
    public void Text_HoldsOnlyTheSentencesOfTheCodesAndTheFallback()
    {
        ResourceManager text = new("DataRelay.Engine.Diagnostics.DiagnosticText", typeof(DiagnosticFormatter).Assembly);
        ResourceSet sentences = text.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!;
        IEnumerable<string> expected = Enum.GetValues<ErrorCode>().Where(code => code != ErrorCode.None).Select(code => code.ToString()).Append("Unknown");

        Assert.Equal(expected.Order(StringComparer.Ordinal), sentences.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order(StringComparer.Ordinal));
    }

    // Whatever the machine's own language, the PLC is written to in English.
    [Fact]
    public void Format_IgnoresTheMachinesLanguage()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("it-IT");

            Assert.Equal("E20002 The database is unreachable. x", Format(ErrorCode.DatabaseUnreachable, "x"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    // When the tag is too short for the whole message it is cut from the end
    // and marked with an ellipsis, so the code and the sentence survive and
    // the technical detail is what is lost. Cutting from the front would drop
    // the code that a support call is about.
    [Fact]
    public void Format_CutsTheDetailBeforeTheSentence()
    {
        string message = DiagnosticFormatter.Format(
            new TransactionError(ErrorCode.ProcedureFailed, new string('x', 200)), TestTypes.Note.LastCharacter, 40);

        Assert.InRange(message.Length, 1, 40);
        Assert.StartsWith("E20001 The stored procedure", message, StringComparison.Ordinal);
        Assert.EndsWith("...", message, StringComparison.Ordinal);
    }

    // The message for the studio is on one line, keeps every character as it
    // came, and is whole up to 3000 characters, more than a database raises for
    // one error; past that it is cut and says so. Risk: a cause in another
    // script read as question marks, a line break splitting the terminal's
    // list, or a detail of any length sent to every open page at each change.
    // Tried with a detail of two lines, one of 2048 characters and one of a
    // million.
    [Fact]
    public void Format_ForTheStudio_IsWholeOnOneLineAndBounded()
    {
        string longest = new('x', 2048);

        Assert.Equal("E20001 The stored procedure reported an error. Però 中 again", Whole("Però 中\r\nagain"));
        Assert.EndsWith(" " + longest, Whole(longest), StringComparison.Ordinal);
        string cut = Whole(new string('x', 1_000_000));
        Assert.Equal(3000, cut.Length);
        Assert.EndsWith("x...", cut, StringComparison.Ordinal);
    }

    private static string Whole(string detail) => DiagnosticFormatter.Format(new TransactionError(ErrorCode.ProcedureFailed, detail));

    private static string Format(ErrorCode code, string detail)
    {
        return DiagnosticFormatter.Format(new TransactionError(code, detail), TestTypes.Prose.LastCharacter, 254);
    }
}
