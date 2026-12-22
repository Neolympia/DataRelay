using System.Text.RegularExpressions;
using DataRelay.Engine.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed partial class ServerCodesTest
{
    // Every code a configuration error can carry has an English text in the
    // page's reference language, and every "config." text of the page is a
    // code the server can send; the build already holds the other languages
    // to the reference. Words of a sentence ("config.family.") are not codes.
    // Risk: a finding the page cannot translate, shown in English to every
    // reader, or a text that no longer matches anything the server says.
    [Fact]
    public void EveryCodeHasItsTextOnThePage_AndNoTextLacksItsCode()
    {
        string[] codes = [.. ServerCodes.All().Order(StringComparer.Ordinal)];

        string reference = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", "i18n", "en.ts"));
        string[] texts = [.. ConfigKey().Matches(reference)
            .Select(match => match.Groups["key"].Value)
            .Where(key => !key.StartsWith("config.family.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

        Assert.NotEmpty(codes);
        Assert.Equal(codes, texts);
    }

    // Every warning a session may raise, by the catalog the studio runs with,
    // has its text in the page's reference language, and every "warning."
    // text of the page is one of them. Risk: a warning the page shows as its
    // bare code, or a text left behind by a warning no piece raises.
    [Fact]
    public void EveryWarningHasItsTextOnThePage_AndNoWarningTextLacksItsCode()
    {
        string[] codes = [.. EngineSetup.Catalog.Warnings.Order(StringComparer.Ordinal)];

        string reference = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", "i18n", "en.ts"));
        string[] texts = [.. WarningKey().Matches(reference).Select(match => match.Groups["key"].Value).Order(StringComparer.Ordinal)];

        Assert.NotEmpty(codes);
        Assert.Equal(codes, texts);
    }

    // Two constants with the same code would let two different sentences
    // share one translation. Risk: the page shows the wrong sentence.
    [Fact]
    public void NoTwoConstantsShareACode()
    {
        IReadOnlyList<string> codes = ServerCodes.All();

        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [GeneratedRegex("^\\s*\"(?<key>config\\.[^\"]+)\":", RegexOptions.Multiline)]
    private static partial Regex ConfigKey();

    [GeneratedRegex("^\\s*\"(?<key>warning\\.[^\"]+)\":", RegexOptions.Multiline)]
    private static partial Regex WarningKey();
}
