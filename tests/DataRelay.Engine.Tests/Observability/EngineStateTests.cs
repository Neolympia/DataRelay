using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Tests.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Observability;

public sealed class EngineStateTests
{
    private const string Name = "T";

    private readonly Station _station = TestTransaction.CreateStation(TestTransaction.Create());

    // Every station is on the dashboard from the start, as waiting with no
    // run and no outcome, instead of appearing only when it first connects.
    [Fact]
    public void Snapshot_BeforeAnythingHappens_ShowsEveryStationWaiting()
    {
        EngineSnapshot snapshot = new EngineState([_station]).Snapshot();

        StationSnapshot station = Assert.Single(snapshot.Stations);
        Assert.Equal(StationStatus.Waiting, station.Status);
        TransactionSnapshot transaction = Assert.Single(station.Transactions);
        Assert.Equal(0, transaction.Runs);
        Assert.Equal(RunOutcome.None, transaction.LastOutcome);
        Assert.Null(transaction.LastRunAt);
    }

    // Why a station is not connected is kept no longer than any other text the
    // studio shows. Tried with a reason of a million characters. Risk: a
    // server at the PLC's address that writes a long error, sent whole to
    // every open page at each change.
    [Fact]
    public void Snapshot_OfALongConnectionError_HoldsItsStart()
    {
        var state = new EngineState([_station]);

        state.ForStation(_station).Disconnected("Refused: " + new string('x', 1_000_000));

        string? shown = state.Snapshot().Stations[0].LastConnectionError;
        Assert.StartsWith("Refused: xxx", shown, StringComparison.Ordinal);
        Assert.InRange(shown!.Length, 1, 510);
    }

    // A failed run is counted as a run and as a failure, and its message and
    // duration are kept as reported, so the dashboard shows the operator why
    // the run failed in the engine's own words rather than a second wording.
    [Fact]
    public void Snapshot_AfterAFailedRun_CarriesItsMessage()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.Connecting();
        observer.Connected();
        observer.RunStarted(Name);
        observer.RunFailed(
            Name,
            TimeSpan.FromMilliseconds(120),
            "E20001 The stored procedure reported an error. Deadlock victim");

        TransactionSnapshot transaction = state.Snapshot().Stations[0].Transactions[0];
        Assert.Equal(1, transaction.Runs);
        Assert.Equal(1, transaction.Failures);
        Assert.Equal(RunOutcome.Failed, transaction.LastOutcome);
        Assert.Equal("E20001 The stored procedure reported an error. Deadlock victim", transaction.LastErrorMessage);
        Assert.Equal(120, transaction.LastDurationMs);
    }

    // A run cancelled by a newer start never answered the PLC, so counting
    // it either way would misrepresent what the machine saw.
    [Fact]
    public void Snapshot_SupersededRun_CountsAsNeitherSuccessNorFailure()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.RunStarted(Name);
        observer.RunSuperseded(Name);

        TransactionSnapshot transaction = state.Snapshot().Stations[0].Transactions[0];
        Assert.Equal(1, transaction.Runs);
        Assert.Equal(0, transaction.Failures);
        Assert.Equal(RunOutcome.Superseded, transaction.LastOutcome);
    }

    // A station's Since is when it entered its present status, so reporting
    // the same status again must not move it; otherwise the dashboard would
    // hide how long a line has really been connected.
    [Fact]
    public void Since_OnlyMovesWhenTheStatusActuallyChanges()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.Connecting();
        observer.Connected();
        DateTimeOffset connectedAt = state.Snapshot().Stations[0].Since;

        observer.Connected();

        Assert.Equal(connectedAt, state.Snapshot().Stations[0].Since);
    }

    // The connection's error stays through the retries, while it is the reason
    // the station is not connected, and goes once the station connects, a clean
    // stop afterwards included. Risk: a retry that hides why a station is down, or
    // a stopped station shown with the cause of an outage long over.
    [Fact]
    public void LastConnectionError_LastsThroughRetriesAndEndsOnceConnected()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.Disconnected("refused");
        observer.Connecting();
        Assert.Equal("refused", state.Snapshot().Stations[0].LastConnectionError);

        observer.Connected();
        Assert.Null(state.Snapshot().Stations[0].LastConnectionError);

        observer.Disconnected(null);
        Assert.Null(state.Snapshot().Stations[0].LastConnectionError);
    }

    // A station shows one warning per code, the one its session raised last
    // (the session raises them in order), beside those of other codes; a new
    // connection starts again from none. Risk: a station that reconnected to
    // a PLC since mended still shown with the old warning, warnings of one
    // code piling up, or one code's warning hiding another's. Tried with
    // counts 120 then 150 of one code and one of another in one session,
    // then a reconnection.
    [Fact]
    public void Warnings_AreTheSessionsLatestPerCode_AndEndWithIt()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);
        PlcWarning other = Warning("warning.other", 1);

        observer.Connecting();
        observer.Connected();
        observer.Warned(Warning("warning.byName", 120));
        observer.Warned(other);
        observer.Warned(Warning("warning.byName", 150));
        Assert.Equal(
            [("warning.byName", 150), ("warning.other", 1)],
            state.Snapshot().Stations[0].Warnings.Select(warning => (warning.Code, (int)warning.Values["count"])).Order());

        observer.Disconnected("lost");
        observer.Connecting();
        Assert.Empty(state.Snapshot().Stations[0].Warnings);
    }

    private static PlcWarning Warning(string code, int count) => new(code, new Dictionary<string, object> { ["count"] = count });

    // A change to the state raises the version number, which is how a reader
    // asks whether anything is new. A change that left it alone would never
    // be shown until something else happened.
    [Fact]
    public void Version_MovesOnEveryUpdateSoAReaderCanTellThereIsSomethingNew()
    {
        var state = new EngineState([_station]);
        long before = state.Version;

        state.ForStation(_station).RunStarted(Name);

        Assert.True(state.Version > before);
    }

    // The engine only reports on stations it tracks, but an unknown one must
    // be ignored rather than take a station down.
    [Fact]
    public void ForStation_Unknown_IsIgnoredRatherThanFatal()
    {
        var state = new EngineState([_station]);
        Station other = _station with { Plc = _station.Plc with { StationName = "Elsewhere" } };

        state.ForStation(other).RunStarted(Name);

        Assert.Equal(0, state.Snapshot().Stations[0].Transactions[0].Runs);
    }

    // Tracking a station that was not there adds it to the state snapshot and
    // raises the version, so a station applied while running appears on the
    // dashboard.
    [Fact]
    public void Track_ANewStation_AddsItAndCountsAsAChange()
    {
        var state = new EngineState([]);
        long before = state.Version;

        state.Track(_station);

        Assert.Single(state.Snapshot().Stations);
        Assert.True(state.Version > before);
    }

    // Tracking a station already there replaces its state and its counters
    // start again from zero, because the old ones describe a configuration
    // that no longer runs.
    [Fact]
    public void Track_AStationAlreadyThere_ReplacesItsState()
    {
        var state = new EngineState([_station]);
        state.ForStation(_station).RunStarted(Name);

        state.Track(_station);

        TransactionSnapshot transaction = Assert.Single(state.Snapshot().Stations).Transactions[0];
        Assert.Equal(0, transaction.Runs);
    }

    // Forgetting a station, found by its name whatever the case, removes it
    // from the state snapshot and raises the version, so a removed station does
    // not stay on the dashboard.
    [Fact]
    public void Forget_RemovesTheStation()
    {
        var state = new EngineState([_station]);
        long before = state.Version;

        state.Forget(_station.Name.ToUpperInvariant());

        Assert.Empty(state.Snapshot().Stations);
        Assert.True(state.Version > before);
    }

    // The snapshot lists stations ordered by name, ignoring upper and lower
    // case, whatever the order they were tracked in, so a station that is
    // replaced keeps its place on the dashboard and a lower-case name does
    // not sink below every capital one. Names that differ only in case are
    // the same station, and tracking one replaces the other.
    [Fact]
    public void Snapshot_ListsStationsByName()
    {
        var state = new EngineState([]);
        state.Track(_station with { Plc = _station.Plc with { StationName = "line3" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "Line2" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "alpha" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "Line10" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "Zulu" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "Line1" } });
        state.Track(_station with { Plc = _station.Plc with { StationName = "LINE2" } });

        Assert.Equal(["alpha", "Line1", "Line10", "LINE2", "line3", "Zulu"], state.Snapshot().Stations.Select(station => station.Name));
    }

    // Everything that changes what a station shows moves the version the
    // dashboard watches: its connecting, a warning of the session, its
    // connection and loss, and a revision of the station. A change that left
    // the version alone would not reach a dashboard until something else
    // did, and the operator would read a station as it was. Tried with each
    // call in turn.
    [Fact]
    public void EveryChangeOfAStation_MovesTheVersion()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);
        List<long> versions = [state.Version];

        observer.Connecting();
        versions.Add(state.Version);
        observer.Warned(new PlcWarning("warning.test", new Dictionary<string, object> { ["count"] = 1 }));
        versions.Add(state.Version);
        observer.Connected();
        versions.Add(state.Version);
        observer.Disconnected("link lost");
        versions.Add(state.Version);
        observer.Revised(_station, []);
        versions.Add(state.Version);

        Assert.Equal(versions.Order(), versions);
        Assert.Equal(versions.Count, versions.Distinct().Count());
    }

    // A station that is connecting shows the status Connecting, one of its
    // own. Risk: a station trying for minutes to reach its PLC shown as idle.
    [Fact]
    public void AStationConnecting_ShowsItself()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.Connecting();

        Assert.Equal(StationStatus.Connecting, state.Snapshot().Stations[0].Status);
    }

    // The last reason a connection failed is the newest one given, kept
    // through a call that gives none, and forgotten once the station has
    // connected. Risk: the dashboard showing the first failure of a day of
    // retries as the cause of the present one, or a failure long past as the
    // cause of a clean stop.
    [Fact]
    public void TheLastConnectionError_IsTheNewestGiven_UntilTheStationConnects()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);

        observer.Disconnected("first");
        observer.Disconnected("second");
        Assert.Equal("second", state.Snapshot().Stations[0].LastConnectionError);

        observer.Disconnected(null);
        Assert.Equal("second", state.Snapshot().Stations[0].LastConnectionError);

        observer.Connected();
        Assert.Null(state.Snapshot().Stations[0].LastConnectionError);
    }
}
