using System.Text.Json.Nodes;
using CsCheck;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// The station files the studio and the engine read are written by people,
// pasted, cut short and edited by hand. Starting from the samples, a few
// random edits at a time (a field removed, renamed or set to a value of the
// wrong kind or at an extreme, an element copied many times, the text cut
// short) must always come back as a verdict, never as an exception.
[Collection(PropertyTests.Name)]
public sealed class StationFileFuzzTests
{
    private static readonly string[] Samples =
    [
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "station.example.json")),
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "linea1.json")),
    ];

    // The samples, and each again with every operator of a comparison and
    // every kind of event in turn, which the samples leave at their first.
    internal static readonly string[] Seeds = [.. Samples, .. Samples.SelectMany(Varied)];

    // The values a station's fields take beside the common ones: an
    // endpoint, durations at their edges, a piece no catalog has.
    internal static readonly Func<JsonNode?>[] StationValues =
    [
        () => "opc.tcp://",
        () => "00:00:00",
        () => "-00:00:01",
        () => "10675199.02:48:05.4775807",
        () => new JsonObject { ["Kind"] = "Unknown" },
    ];

    // Whatever a station file holds, reading it gives a verdict: a station
    // with no error, or no station and at least one error naming where. An
    // exception instead would turn a typing mistake into a crash of the
    // editor's request or of the engine's start, and leave the user without
    // the list of what to fix.
    [Fact]
    public void AnyEditedStationFile_GivesAVerdict_NeverAnException()
    {
        JsonFuzz.Edited(Seeds, StationValues).Sample(text =>
        {
            StationParseResult result = StationFile.Parse(text, EngineSetup.Catalog);

            Assert.Equal(result.Succeeded, result.Errors.Count == 0);
            Assert.All(result.Errors, error => Assert.False(string.IsNullOrWhiteSpace(error.Path)));
        }, iter: 3000);
    }

    private static IEnumerable<string> Varied(string sample) =>
        Enum.GetNames<ComparisonOperator>().Select((name, at) =>
        {
            string[] kinds = Enum.GetNames<EventKind>();
            JsonNode root = JsonNode.Parse(sample)!;
            SetEvery(root, "compare", name);
            SetEvery(root, "event", kinds[at % kinds.Length]);
            return root.ToJsonString();
        });

    // The operator or the kind of every block of that name.
    private static void SetEvery(JsonNode? node, string block, string name)
    {
        if (node is JsonObject fields)
        {
            if (fields[block] is JsonObject found)
            {
                found["is"] = name;
            }

            foreach (KeyValuePair<string, JsonNode?> field in fields)
            {
                SetEvery(field.Value, block, name);
            }
        }
        else if (node is JsonArray items)
        {
            foreach (JsonNode? item in items)
            {
                SetEvery(item, block, name);
            }
        }
    }
}
