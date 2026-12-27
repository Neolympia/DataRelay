using System.Diagnostics;
using DataRelay.Contracts;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed class ConfigurationDiffTest
{
    // What a comparison costs grows with the two texts and not with the square
    // of their elements: twenty thousand named elements against as many others
    // take moments, where a search of each among all would take minutes. Risk:
    // one saved text holding a processor each time anybody compares it.
    [Fact]
    public void Comparing_ThousandsOfNamedElements_TakesMoments()
    {
        static string Text(string prefix) => $"[{string.Join(',', Enumerable.Range(0, 20_000).Select(index => $$"""{"name":"{{prefix}}{{index}}"}"""))}]";
        long start = Stopwatch.GetTimestamp();

        IReadOnlyList<ConfigurationDifference> differences = ConfigurationDiff.Compare(Text("a"), Text("b"), TestCatalog.Instance);

        Assert.Equal(40_000, differences.Count);
        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    private static readonly string Online = StationConfigJson.Serialize(TestStation.Config());

    // Rule: the same station written by hand, with other indentation and
    // other key case, is no difference. Risk: an operator told that a station
    // differs from what runs when nothing that matters changed, until the
    // warning means nothing.
    [Fact]
    public void SameContentWrittenDifferently_IsNoDifference()
    {
        string offline = Online.Replace("\"name\"", "\"Name\"", StringComparison.Ordinal).Replace("  ", "    ", StringComparison.Ordinal)
            .Replace("\"test\"", "\"TEST\"", StringComparison.Ordinal).Replace("\"host\"", "\"Host\"", StringComparison.Ordinal);

        Assert.Empty(ConfigurationDiff.Compare(Online, offline, TestCatalog.Instance));
    }

    // A field of a piece's section written by hand in another case is
    // reported at the path the server's errors use, as the piece names its
    // section and its fields. Risk: a difference the page cannot label, at a
    // path no error points to.
    [Fact]
    public void AChangeInASectionWrittenInAnotherCase_IsReportedAtItsUsualPath()
    {
        string offline = StationConfigJson.Serialize(TestStation.Config().ReachedAt("10.0.0.5"))
            .Replace("\"test\"", "\"TEST\"", StringComparison.Ordinal).Replace("\"host\"", "\"HOST\"", StringComparison.Ordinal);

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(Online, offline, TestCatalog.Instance));

        Assert.Equal(TestStation.HostPath, difference.Path);
    }

    // A changed field is reported once, with its path and the value on each
    // side. The operator must see what differs and from what to what, and not
    // any other difference.
    [Fact]
    public void ChangedField_IsReportedWithItsPathAndBothValues()
    {
        string offline = StationConfigJson.Serialize(TestStation.Config().ReachedAt("10.0.0.5"));

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(Online, offline, TestCatalog.Instance));

        Assert.Equal(TestStation.HostPath, difference.Path);
        Assert.Equal("\"plc\"", difference.Online);
        Assert.Equal("\"10.0.0.5\"", difference.Offline);
    }

    // A station that did not exist before brings every field with it, and
    // none of them is said to have had a default value until then.
    [Fact]
    public void MissingSide_ListsEveryFieldAsAddedOrRemoved()
    {
        IReadOnlyList<ConfigurationDifference> added = ConfigurationDiff.Compare(null, Online, TestCatalog.Instance);
        IReadOnlyList<ConfigurationDifference> removed = ConfigurationDiff.Compare(Online, null, TestCatalog.Instance);

        Assert.All(added, difference => Assert.Null(difference.Online));
        Assert.All(removed, difference => Assert.Null(difference.Offline));
        Assert.Contains(added, difference => difference.Path == "Plc" && difference.Offline!.Contains("\"plc\"", StringComparison.Ordinal));
        Assert.Equal(added.Select(difference => difference.Path), removed.Select(difference => difference.Path));
    }

    // Transactions are matched by name, not by place, so one added at the top
    // is one addition rather than every transaction after it looking changed.
    [Fact]
    public void TransactionAddedInFront_IsOneAddition()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig added = config.Transactions![0]! with { Name = "First" };
        string offline = StationConfigJson.Serialize(config with { Transactions = [added, .. config.Transactions] });

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(Online, offline, TestCatalog.Instance));

        Assert.Equal("Transactions[\"First\"]", difference.Path);
        Assert.Null(difference.Online);
        Assert.NotNull(difference.Offline);
    }

    // A list one side lacks, or holds empty, is an empty list: each element of
    // the other is one difference of its own, named as in any list, so a
    // station never applied lists each transaction under its name; an empty
    // list against none is still one difference. Otherwise
    // one difference would carry the whole list, and a transaction's tile on
    // the page, which looks for its own name, would not know it differs.
    [Fact]
    public void ListMissingOrEmptyOnOneSide_ListsEachElementByName()
    {
        StationConfig config = TestStation.Config();
        string empty = StationConfigJson.Serialize(config with { Transactions = [] });
        string[] names = [.. config.Transactions!.Select(transaction => $"Transactions[\"{transaction!.Name}\"]")];

        IReadOnlyList<ConfigurationDifference> neverApplied = ConfigurationDiff.Compare(null, Online, TestCatalog.Instance);
        IReadOnlyList<ConfigurationDifference> fromNone = ConfigurationDiff.Compare(empty, Online, TestCatalog.Instance);

        Assert.All(names, name => Assert.Single(neverApplied, difference => difference.Path == name));
        Assert.Equal(names, fromNone.Select(difference => difference.Path));
        Assert.DoesNotContain(neverApplied, difference => difference.Path == "Transactions");
        Assert.Single(ConfigurationDiff.Compare(null, empty, TestCatalog.Instance), difference => difference.Path == "Transactions");
    }

    // A difference inside a transaction is named by the transaction's name
    // and the step index, not by its place in the list. Otherwise the path
    // would point at the wrong transaction when the list changes.
    [Fact]
    public void FieldDeepInsideATransaction_IsPathedThroughItsName()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        StepConfig execute = transaction.Steps![1];
        TransactionConfig changed = transaction with
        {
            Steps = [transaction.Steps[0], execute with { Execute = execute.Execute! with { ProcedureName = "dbo.Other" } }]
        };
        string offline = StationConfigJson.Serialize(config with { Transactions = [changed] });

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(Online, offline, TestCatalog.Instance));

        Assert.Equal($"Transactions[\"{TestStation.TransactionName}\"].Steps[1].Execute.ProcedureName", difference.Path);
    }

    // A name stands in a path between quotes, its own quotes and backslashes
    // marked, so it reads as nothing but a name: tried with one that is a
    // number and one that closes the bracket and goes on as a path. Risk:
    // whoever approves shown the change under another transaction, or under a
    // field that did not change.
    [Theory]
    [InlineData("1", """Transactions["1"].Overclock""")]
    [InlineData("""A"].Start""", """Transactions["A\"].Start"].Overclock""")]
    [InlineData("""A\""", """Transactions["A\\"].Overclock""")]
    public void ANameThatReadsAsAPath_StaysAName(string name, string path)
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]! with { Name = name };
        string online = StationConfigJson.Serialize(config with { Transactions = [transaction] });
        string offline = StationConfigJson.Serialize(config with { Transactions = [transaction with { Overclock = 10 }] });

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(online, offline, TestCatalog.Instance));

        Assert.Equal(path, difference.Path);
    }

    // A list whose elements carry no name (a transaction's steps) is compared
    // place by place, so an element one side has beyond the end of the other
    // is one difference at its own index, with the side that lacks it null,
    // whichever side is the longer. Tried with two steps against three and
    // the reverse. Risk: a step added or dropped at the end of a transaction
    // going unreported, or the comparison failing on the shorter list.
    [Fact]
    public void StepAtTheEndOfOneSideOnly_IsReportedAtItsIndex()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        string longer = StationConfigJson.Serialize(config with { Transactions = [transaction with { Steps = [.. transaction.Steps!, transaction.Steps[0]] }] });
        string path = $"Transactions[\"{TestStation.TransactionName}\"].Steps[2]";

        ConfigurationDifference added = Assert.Single(ConfigurationDiff.Compare(Online, longer, TestCatalog.Instance));
        ConfigurationDifference removed = Assert.Single(ConfigurationDiff.Compare(longer, Online, TestCatalog.Instance));

        Assert.Equal((path, null as string), (added.Path, added.Online));
        Assert.NotNull(added.Offline);
        Assert.Equal((path, null as string), (removed.Path, removed.Offline));
        Assert.NotNull(removed.Online);
    }

    // A difference is pathed by the keys the studio writes, whatever the case
    // the side listed first was written in: a station written by hand with
    // its keys in capitals, its controller and its piece's section too, is
    // first written back as the studio writes it. Tried with the running side
    // written so, against a file with another controller and another host,
    // which give "Controller" and the piece's own section and field.
    // Risk: a difference the page cannot label, at a path no error points
    // to, because the file was not written by the studio.
    [Fact]
    public void ADifferenceInAStationWrittenInCapitals_IsPathedByTheStudiosKeys()
    {
        string written = Online.Replace("\"controller\"", "\"CONTROLLER\"", StringComparison.Ordinal)
            .Replace("\"test\"", "\"TEST\"", StringComparison.Ordinal).Replace("\"host\"", "\"HOST\"", StringComparison.Ordinal);
        string changed = StationConfigJson.Serialize(TestStation.Config().ReachedAt("10.0.0.5") with { Controller = "Other" });

        Assert.Contains("\"CONTROLLER\"", written, StringComparison.Ordinal);
        Assert.Contains("\"HOST\"", written, StringComparison.Ordinal);
        Assert.Equal(
            ["Controller", TestStation.HostPath],
            ConfigurationDiff.Compare(written, changed, TestCatalog.Instance).Select(difference => difference.Path).Order(StringComparer.Ordinal));
    }

    // Differences whose paths would together be longer than eight million
    // characters are told as one, the two files whole, at the path of the
    // whole file. Tried with one name of a hundred thousand characters over a
    // few hundred steps, all different. Risk: a saved file within its size
    // whose comparison takes more memory than there is, and stops every
    // station with it.
    [Fact]
    public void DifferencesUnderAVeryLongName_AreToldAsOne()
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]! with { Name = new string('n', 100_000) };
        StepConfig[] steps = [.. Enumerable.Repeat(transaction.Steps![0], 300)];
        string online = StationConfigJson.Serialize(config with { Transactions = [transaction with { Steps = steps }] });
        string offline = StationConfigJson.Serialize(config with { Transactions = [transaction with { Steps = [.. steps.Select(_ => transaction.Steps[1])] }] });

        ConfigurationDifference difference = Assert.Single(ConfigurationDiff.Compare(online, offline, TestCatalog.Instance));

        Assert.Equal("$", difference.Path);
        Assert.NotNull(difference.Online);
        Assert.NotNull(difference.Offline);
    }

    // A broken file can still be compared: whatever differs is shown.
    [Fact]
    public void FileThatIsNotJson_IsStillCompared()
    {
        IReadOnlyList<ConfigurationDifference> differences = ConfigurationDiff.Compare(Online, "{ nope", TestCatalog.Instance);

        Assert.Equal("$", Assert.Single(differences).Path);
    }
}
