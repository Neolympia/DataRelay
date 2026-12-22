using System.Text.RegularExpressions;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Programs;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// The stations the repository shows, read with the pieces compiled in, as
// the installed program reads them.
public sealed partial class SampleStationsTests
{
    // The sample station shipped with the program passes the same validation
    // as any station, and its transactions and timeouts are read as written.
    // It is the file integrators copy, so a sample that no longer loads would
    // fail them at their first start.
    [Fact]
    public async Task Parse_SampleStation_IsAccepted()
    {
        StationParseResult result = StationFile.Parse(await ReadAsync("station.example.json"), EngineSetup.Catalog);

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.Equal(2, result.Station.Transactions.Count);
        Assert.Equal(TimeSpan.FromSeconds(30), result.Station.Transactions[1].Steps.OfType<ExecuteStep>().Single().Timeout);
    }

    // The demo station writes its tags in the one spelling the engine carries,
    // names joined by dots, so the engine takes each as it is written. Risk: a
    // sample people copy whose addresses the engine refuses or rewrites.
    [Fact]
    public async Task Parse_DemoStation_IsAcceptedWithS7Addresses()
    {
        StationParseResult result = StationFile.Parse(await ReadAsync("linea1.json"), EngineSetup.Catalog);

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.Equal("Workability.Trigger", Assert.IsType<Compare>(result.Station.Transactions[0].Start).Tag.Address);
    }

    // A block holds one kind; a file that also said "read": null beside
    // "execute" would read, to whoever opens it, as if it held two. Tried on
    // the sample, with its reads, writes and procedures.
    [Fact]
    public async Task Serialize_LeavesAbsentFieldsOut_AndReadsBackTheSame()
    {
        StationConfig config = StationConfigJson.Deserialize(await ReadAsync("station.example.json"))!;

        string written = StationConfigJson.Serialize(config);

        Assert.DoesNotContain("null", written, StringComparison.Ordinal);
        Assert.Equal(written, StationConfigJson.Serialize(StationConfigJson.Deserialize(written)!));
    }

    // The station shown in the README is the first file a newcomer copies, so
    // it must load as a valid station, with the transaction it describes. An
    // example only written by hand would drift from the format unnoticed and
    // fail whoever starts from it.
    [Fact]
    public void ReadmeStation_LoadsAsAValidStation()
    {
        string readme = File.ReadAllText(Path.Combine(Repository.Root(), "README.md"));
        Match example = JsonBlock().Match(readme);
        Assert.True(example.Success, "The README shows no station in a json block.");

        StationParseResult result = StationFile.Parse(example.Groups[1].Value, EngineSetup.Catalog);

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.Equal("StartBatch", Assert.Single(result.Station.Transactions).Name);
    }

    private static Task<string> ReadAsync(string name) =>
        File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, name), TestContext.Current.CancellationToken);

    // The first fenced block marked as JSON.
    [GeneratedRegex(@"^```json\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex JsonBlock();
}
