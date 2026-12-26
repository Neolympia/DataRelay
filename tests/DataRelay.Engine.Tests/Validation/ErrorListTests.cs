using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Validation;

public sealed class ErrorListTests
{
    // Up to the most it lists, every problem is there as it was found, and
    // nothing else. Risk: a station with a few mistakes told that it has more
    // than it does, or with one of them left out.
    [Fact]
    public void AsManyProblemsAsItLists_AreAllThere()
    {
        ErrorList errors = [.. Enumerable.Range(0, ErrorList.Most).Select(Problem)];

        Assert.Equal(Enumerable.Range(0, ErrorList.Most).Select(i => $"Path{i}"), errors.Select(error => error.Path));
        Assert.Equal(ErrorList.Most, errors.Total);
        Assert.False(errors.Full);
    }

    // Past the most it lists, the first ones stay, a last entry says there
    // are more, and the total goes on counting, also when a list already cut
    // is added to another. Risk: a part of a station found wrong after the
    // hundredth problem taken for sound, or somebody who corrects what is
    // listed believing it was all.
    [Fact]
    public void PastTheMostItLists_ALastEntrySaysThereAreMore()
    {
        ErrorList part = [.. Enumerable.Range(0, ErrorList.Most + 50).Select(Problem)];
        ErrorList whole = [Problem(-1)];
        whole.AddRange(part);

        Assert.Equal(ErrorList.Most + 50, part.Total);
        foreach (ErrorList list in new[] { part, whole })
        {
            Assert.True(list.Full);
            Assert.Equal(ErrorList.Most + 1, list.Count());
            Assert.Equal(FieldCodes.MoreProblems, list.Last().Code);
            Assert.Single(list, error => error.Code == FieldCodes.MoreProblems);
        }
    }

    // The texts of a problem are cut to a length anybody reads, between whole
    // characters, and its numbers left as they are. Risk: a name of a
    // megabyte repeated by every message that quotes it, or a text cut in the
    // middle of a character, which JSON refuses to write.
    [Fact]
    public void LongTexts_AreCut_BetweenWholeCharacters()
    {
        string name = new string('n', ErrorList.LongestText - 1) + "😀 and more";

        ErrorList errors = [new ConfigurationError(name, "code", name, new Dictionary<string, object> { ["name"] = name, ["max"] = 7 })];

        ConfigurationError error = Assert.Single(errors);
        string cut = new string('n', ErrorList.LongestText - 1) + "…";
        Assert.Equal((cut, "code", cut), (error.Path, error.Code, error.Message));
        Assert.Equal(cut, error.Values!["name"]);
        Assert.Equal(7, error.Values["max"]);
    }

    // A station full of mistakes answers no more than the list holds, errors
    // and warnings alike, however long the names it repeats. Risk: a file of
    // two megabytes that comes back as gigabytes at every look at the
    // stations, and stops the plant for lack of memory.
    [Fact]
    public void AStationFullOfMistakes_AnswersAListOfLimitedSize()
    {
        string packet = new('p', 200_000);
        var read = new StepConfig(Read: new ReadStepConfig(packet, [new ReadTagConfig("A", "Plc/A", "Count")]));
        var write = new StepConfig(Write: new WriteStepConfig(null, [.. Enumerable.Repeat(new WriteTagConfig("Plc/B", "Count", From: "Nope"), 2_000)], FromPacket: packet));
        StationConfig config = StationConfigJson.Deserialize(TestStation.Json("Crowded"))! with
        {
            Transactions = [.. Enumerable.Range(0, 1_000).Select(i => new TransactionConfig($"T{i}", null, [], [read, write], null))]
        };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        Assert.Equal(ErrorList.Most + 1, result.Errors.Count);
        Assert.InRange(result.Warnings.Count, 1, ErrorList.Most + 1);
        Assert.All(result.Errors, error => Assert.InRange(error.Message.Length, 1, ErrorList.LongestText + 1));
    }

    private static ConfigurationError Problem(int i) => new($"Path{i}", "code", "Wrong.");
}
