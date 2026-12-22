using System.Text.Json;
using System.Text.Json.Nodes;
using CsCheck;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// The studio writes a station back from the contracts it read it into: what
// the engine then reads has to be what the person had.
[Collection(PropertyTests.Name)]
public sealed class StationRoundTripTest
{
    // Any station file edited from the samples that the contracts read is
    // written back holding every value the file held, whatever its layout
    // and the case of its fields' names, with no null written for a field
    // left out; that text reads and writes again to itself, and the engine
    // judges it as it judged the file: a station both times or the same
    // errors and warnings, by path and code. Risk: a field lost or changed
    // in the writing (a value left out as if it were a default, a
    // converter that does not read what it writes), so that saving a
    // station from the page changes what its PLC is served, or turns a
    // valid station into an invalid one.
    [Fact]
    public void AnyStationTheContractsRead_IsWrittenBackAsItWasJudged()
    {
        int readable = 0;
        JsonFuzz.Edited(StationFileFuzzTests.Seeds, StationFileFuzzTests.StationValues).Sample(text =>
        {
            if (Read(text) is not { } config)
            {
                return;
            }

            Interlocked.Increment(ref readable);
            string written = StationConfigJson.Serialize(config);
            JsonNode? read = Plain(JsonNode.Parse(text, documentOptions: AsRead));
            Assert.True(Holds(Plain(JsonNode.Parse(written)), read), written);
            Assert.Equal(written, StationConfigJson.Serialize(StationConfigJson.Deserialize(written)!));
            Assert.Equal(Verdict(text), Verdict(written));
        }, iter: 3000);

        // Too few files the contracts read, and the rule was hardly tried.
        Assert.True(readable >= 300, $"{readable} of 3000 edited files were read.");
    }

    private static readonly JsonDocumentOptions AsRead = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // The file's values as the contracts read them: a field's name in any
    // case, a field set to null as one left out.
    private static JsonNode? Plain(JsonNode? node) => node switch
    {
        JsonObject fields => new JsonObject(fields
            .Where(field => field.Value is not null)
            .Select(field => KeyValuePair.Create(field.Key.ToUpperInvariant(), Plain(field.Value)))),
        JsonArray items => new JsonArray([.. items.Select(Plain)]),
        _ => node?.DeepClone(),
    };

    // Whether every value of part is in whole, at the same place: a field
    // whole has beyond them is one the contracts give a value by default.
    private static bool Holds(JsonNode? whole, JsonNode? part) => (whole, part) switch
    {
        (JsonObject all, JsonObject some) => some.All(field => all.ContainsKey(field.Key) && Holds(all[field.Key], field.Value)),
        (JsonArray all, JsonArray some) => all.Count == some.Count && all.Zip(some).All(pair => Holds(pair.First, pair.Second)),
        _ => JsonNode.DeepEquals(whole, part),
    };

    private static StationConfig? Read(string text)
    {
        try
        {
            return StationConfigJson.Deserialize(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Verdict(string text)
    {
        StationParseResult result = StationFile.Parse(text, EngineSetup.Catalog);
        return string.Join('\n', [
            result.Succeeded ? "station" : "none",
            .. result.Errors.Select(error => $"error {error.Path} {error.Code}"),
            .. result.Warnings.Select(warning => $"warning {warning.Path} {warning.Code}"),
        ]);
    }
}
