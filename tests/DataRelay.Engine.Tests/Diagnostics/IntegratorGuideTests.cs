using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using DataRelay.Engine.Diagnostics;
using Xunit;

namespace DataRelay.Engine.Tests.Diagnostics;

// The error codes are a contract with whoever programs the PLC, and the
// guide in docs/integrators.md is where that contract is read. A code added
// or a sentence reworded without the guide following would leave integrators
// with a table that is quietly wrong, so the table is checked against the
// enum and against the sentences the engine really writes.
public sealed partial class IntegratorGuideTests
{
    private static readonly ResourceManager Sentences =
        new("DataRelay.Engine.Diagnostics.DiagnosticText", typeof(ErrorCode).Assembly);

    // The integrators' guide is the contract with whoever programs the PLC:
    // its table must list every error code with the number, name and sentence
    // the engine really uses, or a PLC gets programmed against codes that are
    // not there.
    [Fact]
    public void Guide_ListsEveryCodeWithItsNumberNameAndSentence()
    {
        List<(int Number, string Name, string Sentence)> rows = [.. ReadTable()];

        List<(int Number, string Name, string Sentence)> expected = [.. Enum.GetValues<ErrorCode>()
            .Where(code => code != ErrorCode.None)
            .Select(code => ((int)code, code.ToString(), SentenceOf(code)))];

        Assert.Equal(expected, rows);
    }

    private static IEnumerable<(int Number, string Name, string Sentence)> ReadTable()
    {
        string guide = File.ReadAllText(Path.Combine(Repository.Root(), "docs", "integrators.md"));
        foreach (Match row in Row().Matches(guide))
        {
            yield return (int.Parse(row.Groups["number"].Value, CultureInfo.InvariantCulture), row.Groups["name"].Value, row.Groups["sentence"].Value.Trim());
        }
    }

    private static string SentenceOf(ErrorCode code)
    {
        string template = Sentences.GetString(code.ToString(), CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException($"{code} has no sentence.");
        return template.Replace("{0}", string.Empty, StringComparison.Ordinal).Trim();
    }

    [GeneratedRegex(@"^\| `(?<number>\d+)` \| `(?<name>\w+)` \| (?<sentence>[^|]+) \|$", RegexOptions.Multiline)]
    private static partial Regex Row();
}
