using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.KeyCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.KeyCopy;

public sealed class CopyPasswordTest
{
    private static readonly string Folder = Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", "keyCopy");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static TheoryData<string> Cases => [.. Read<CaseFile>("passwordCases.json").Cases.Select(c => c.Why)];

    // The server reports exactly the rules the page reports, for every case
    // of passwordCases.json, which the page's tests read too: 15 to 128 NFC
    // characters, the four Unicode classes, at most three equal characters in
    // a row, no common password, no context word of three characters or
    // more. Risk: a page that ticks every rule while the server refuses the
    // password, or the other way round.
    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryCase_GivesTheSameProblemsAsThePage(string why)
    {
        Case shared = Read<CaseFile>("passwordCases.json").Cases.Single(c => c.Why == why);

        IEnumerable<string> problems = CopyPassword.Problems(new Secret(shared.Password), shared.Context)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.ToString()));

        Assert.Equal(shared.Problems, problems);
    }

    // Every entry of the common list is refused, and the list holds only
    // entries that break no other rule, so each is refused for being common
    // alone; the list is the one built into the program. Risk: a program
    // missing the list, or an entry the other rules already refuse, which
    // would hide a broken comparison behind them.
    [Fact]
    public void EveryCommonPassword_IsRefusedForBeingCommonAlone()
    {
        CommonList list = Read<CommonList>("commonPasswords.json");

        Assert.NotEmpty(list.Entries);
        Assert.All(list.Entries, entry => Assert.Equal([CopyPasswordProblem.Common], CopyPassword.Problems(new Secret(entry), [])));
    }

    // A password holding a lone surrogate, high or low, is refused as
    // malformed alone, before it is normalized. It is tested here because no
    // JSON parser of the build reads one from passwordCases.json. Risk: an
    // exception out of the normalization instead of a refusal, or such a
    // password reaching the encryption.
    [Fact]
    public void ALoneSurrogate_IsRefusedAsMalformedAlone()
    {
        Assert.Equal([CopyPasswordProblem.Malformed], CopyPassword.Problems(new Secret("\ud800Correct-Horse-7Battery"), []));
        Assert.Equal([CopyPasswordProblem.Malformed], CopyPassword.Problems(new Secret("Correct-Horse-7Battery\udfff"), []));
    }

    private static T Read<T>(string name) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, name)), Json)!;

    private sealed record CaseFile(IReadOnlyList<Case> Cases);

    private sealed record Case(string Why, string Password, IReadOnlyList<string> Context, IReadOnlyList<string> Problems);

    private sealed record CommonList(IReadOnlyList<string> Entries);
}
