using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// The shape the dashboard's TypeScript mirrors. These names and values are a
// published contract: changing one without changing the page is how a screen
// starts showing blanks nobody can explain.
public sealed class StateJsonTest
{
    private static readonly JsonSerializerOptions Options = Create();

    // Enumerations are written as their names. The page compares the names,
    // and a number would be a silent change whenever the enum is reordered.
    [Fact]
    public void Serialize_WritesEnumsByNameNotByNumber()
    {
        string json = JsonSerializer.Serialize(Snapshot(), Options);

        Assert.Contains("\"status\":\"Connected\"", json, StringComparison.Ordinal);
        Assert.Contains("\"lastOutcome\":\"Failed\"", json, StringComparison.Ordinal);
    }

    // The state snapshot has exactly these fields, in this order, at each level
    // (state snapshot, station, warning, transaction). A renamed or dropped
    // field would leave the page with blanks.
    [Fact]
    public void Serialize_KeepsTheFieldNamesTheDashboardReads()
    {
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(Snapshot(), Options));
        JsonElement root = document.RootElement;

        Assert.Equal(
            ["version", "stations"],
            root.EnumerateObject().Select(property => property.Name));

        Assert.Equal(
            ["name", "address", "status", "since", "lastConnectionError", "warnings", "transactions"],
            root.GetProperty("stations")[0].EnumerateObject().Select(property => property.Name));

        Assert.Equal(
            ["code", "values"],
            root.GetProperty("stations")[0].GetProperty("warnings")[0].EnumerateObject().Select(property => property.Name));

        Assert.Equal(
            [
                "name", "procedureName", "runs", "failures", "lastOutcome",
                "lastRunAt", "lastDurationMs", "lastErrorMessage", "overclockMs"
            ],
            root.GetProperty("stations")[0].GetProperty("transactions")[0]
                .EnumerateObject().Select(property => property.Name));
    }

    // A transaction that has never run reports nulls rather than zeroes, and
    // the page draws an em dash instead of a misleading "0 ms".
    [Fact]
    public void Serialize_NeverRun_LeavesTheTimingsNull()
    {
        Station station = TestStation.Create();
        var state = new EngineState([station]);

        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(state.Snapshot(), Options));
        JsonElement transaction = document.RootElement.GetProperty("stations")[0].GetProperty("transactions")[0];

        Assert.Equal(JsonValueKind.Null, transaction.GetProperty("lastRunAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, transaction.GetProperty("lastDurationMs").ValueKind);
        Assert.Equal(JsonValueKind.Null, transaction.GetProperty("lastErrorMessage").ValueKind);
    }

    private static EngineSnapshot Snapshot()
    {
        Station station = TestStation.Create();
        var state = new EngineState([station]);
        IStationObserver observer = state.ForStation(station);

        observer.Connected();
        observer.Warned(new PlcWarning("warning.test", new Dictionary<string, object> { ["count"] = 3 }));
        observer.RunStarted(TestStation.TransactionName);
        observer.RunFailed(
            TestStation.TransactionName,
            TimeSpan.FromMilliseconds(12),
            "E20001 The stored procedure reported an error. Deadlock victim");

        return state.Snapshot();
    }

    // Mirrors what the host does: web defaults for the casing, plus whatever
    // StateJson adds on top.
    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        StateJson.Configure(options);
        return options;
    }
}
