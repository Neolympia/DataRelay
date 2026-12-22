using System.Globalization;
using System.Resources;

namespace DataRelay.Engine.Diagnostics;

// Composes the one line the operator gets to see on the panel, always in
// English: a PLC tag is a poor place for other scripts, and one language on
// every panel keeps a support call about "E20002" the same conversation
// everywhere. The order is deliberate: the numeric code first, then the
// sentence, then the technical detail - which is also the part a tag too
// small for all three gives up first.
internal static class DiagnosticFormatter
{
    private const string FallbackKey = "Unknown";

    private static readonly ResourceManager Text =
        new("DataRelay.Engine.Diagnostics.DiagnosticText", typeof(DiagnosticFormatter).Assembly);

    // The last character and the length are those the tag the message is
    // written to holds.
    internal static string Format(TransactionError error, char lastCharacter, int? maxLength)
    {
        ArgumentNullException.ThrowIfNull(error);

        return PlcText.ForTag(Compose(error), lastCharacter, maxLength ?? int.MaxValue);
    }

    private static string Compose(TransactionError error)
    {
        // A code with no sentence of its own, defined or not, gets the fallback.
        string template = Text.GetString(error.Code.ToString(), CultureInfo.InvariantCulture)
            ?? Text.GetString(FallbackKey, CultureInfo.InvariantCulture)!;

        return string.Concat(
            "E",
            ((int)error.Code).ToString(CultureInfo.InvariantCulture),
            " ",
            string.Format(CultureInfo.InvariantCulture, template, error.Detail));
    }
}
