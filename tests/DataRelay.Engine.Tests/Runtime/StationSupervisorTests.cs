using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

public sealed class StationSupervisorTests : IAsyncDisposable
{
    private static readonly TimeSpan Backoff = TimeSpan.FromMilliseconds(20);

    private readonly FakePlcSessionFactory _plcs = new();
    private readonly FakeProcedureExecutor _executor = new();
    private readonly EngineState _state = new([]);
    private readonly FixedExecutors _executors;
    private readonly StationSupervisor _supervisor;

    public StationSupervisorTests()
    {
        _executors = new FixedExecutors(_executor);
        _supervisor = new StationSupervisor(_plcs, _executors, _state, NullLoggerFactory.Instance, new StationWaits { Backoff = Backoff });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Applying a station starts it, makes it findable by its name whatever
    // the case, and shows it on the dashboard's state once it has connected.
    [Fact]
    public async Task Apply_StartsTheStationAndShowsIt()
    {
        Station station = Station("Line1");

        await _supervisor.ApplyAsync(station, Ct);
        await WaitForConnectionAsync();

        Assert.Same(station, _supervisor.Find("line1"));
        await Eventually.TrueAsync(() => Snapshot("Line1")?.Status == StationStatus.Connected);
    }

    // A request to retry now reaches the running station of that name,
    // whatever the case, and says when there is none. Risk: the studio told
    // that a station retried when no station of that name runs.
    [Fact]
    public async Task RetryNow_FindsTheRunningStationByName()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);

        Assert.True(_supervisor.RetryNow("line1"));
        Assert.False(_supervisor.RetryNow("Line2"));
    }

    // A station-wide change - here the PLC's address - cannot be made
    // transaction by transaction. The old station is stopped and its session
    // closed before the new one connects: two runners on the same tags would
    // answer the PLC twice.
    [Fact]
    public async Task Apply_StationWideChange_ReplacesTheStationWithoutOverlap()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();
        Station replacement = Moved(Station("Line1"));

        await _supervisor.ApplyAsync(replacement, Ct);
        await WaitForConnectionAsync();

        Assert.True(_plcs.Sessions[0].IsDisposed);
        Assert.Equal(1, _plcs.MostOpenAtOnce);
        Assert.Same(replacement, Assert.Single(_supervisor.Stations));
    }

    // Applying a station whose credential changed since it connected replaces
    // it with a new executor, closing the old session first, while applying
    // with the credential unchanged leaves session and executor alone; both
    // tried in turn. The apply has just checked the procedures against the new
    // value, so staying on the old one would run them on a database nobody
    // checked.
    [Fact]
    public async Task Apply_CredentialChangedSinceConnecting_ReplacesTheStation()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        Assert.False(_plcs.Sessions[0].IsDisposed);
        Assert.Equal(1, _executors.Requests);

        _executors.ExecutorsAreCurrent = false;
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        Assert.True(_plcs.Sessions[0].IsDisposed);
        Assert.Equal(1, _plcs.MostOpenAtOnce);
        Assert.Equal(2, _executors.Requests);
    }

    // Taking a station offline and applying it again asks for a new executor
    // even with nothing else changed. That is the way to a new credential when
    // the station itself has not changed, and without it only restarting the
    // whole service would do.
    [Fact]
    public async Task OfflineAndApply_AsksForANewExecutor()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        await _supervisor.RemoveAsync("Line1", Ct);
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        Assert.Equal(2, _executors.Requests);
    }

    // Applying a station with another name leaves the ones already running
    // untouched, session included: adding a line must not interrupt the
    // others.
    [Fact]
    public async Task Apply_AnotherStation_LeavesTheRunningOneAlone()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        await _supervisor.ApplyAsync(Station("Line2"), Ct);
        await WaitForConnectionAsync();

        Assert.False(_plcs.Sessions[0].IsDisposed);
        Assert.Equal(["Line1", "Line2"], _supervisor.Stations.Select(station => station.Name));
    }

    // Restarting the station while a stored procedure is running lets it
    // finish and answer the PLC; the new station starts afterwards.
    [Fact]
    public async Task Apply_StationWideChangeWhileARunIsInFlight_LetsItFinishAndAnswerFirst()
    {
        FakePlcSession session = await RunInFlightAsync(TimeSpan.FromMilliseconds(300));

        await _supervisor.ApplyAsync(Moved(Station("Line1")), Ct);

        Assert.Equal(0, _executor.Cancelled);
        Assert.Equal(true, session.LastWritten(TestProgram.DoneAddress));
        Assert.True(session.IsDisposed);
    }

    // With a hundred transactions on a line, editing one must leave the
    // others alone: same session, same subscription, counters kept.
    [Fact]
    public async Task Apply_OneTransactionChanged_OnlyThatOneRestarts()
    {
        await _supervisor.ApplyAsync(Pair("Line1", slowerB: false), Ct);
        FakePlcSession session = await ArmedSessionAsync(2);
        await RunOnceAsync(session, TestProgram.TriggerAddress);

        await _supervisor.ApplyAsync(Pair("Line1", slowerB: true), Ct);

        Assert.False(session.IsDisposed);
        Assert.Single(_plcs.Sessions);
        Assert.Equal(1, session.WatchesMadeTo(TestProgram.TriggerAddress));
        Assert.Equal(2, session.WatchesMadeTo(TriggerB));
        Assert.Equal(2, session.WatchCount);
        Assert.Equal(1, Snapshot("Line1")!.Transactions.Single(t => t.Name == "A").Runs);
    }

    // The transaction left alone keeps serving its PLC while the other one
    // is being replaced, run in flight included.
    [Fact]
    public async Task Apply_OneTransactionChanged_TheOthersRunInFlightIsUntouched()
    {
        await _supervisor.ApplyAsync(Pair("Line1", slowerB: false), Ct);
        FakePlcSession session = await ArmedSessionAsync(2);
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        session.Set(TestProgram.InputAddress, 5);
        session.Raise(TestProgram.TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        await _supervisor.ApplyAsync(Pair("Line1", slowerB: true), Ct);
        await Eventually.TrueAsync(() => Snapshot("Line1")?.Transactions.Single(t => t.Name == "A").Runs == 1
            && Snapshot("Line1")?.Transactions.Single(t => t.Name == "A").LastOutcome == RunOutcome.Succeeded);

        Assert.Equal(0, _executor.Cancelled);
    }

    // The answer to the PLC is bounded by the station's write timeout, which
    // no program carries: a transaction whose blocks did not change must
    // still answer under the new value. The write never ends and the old value
    // cannot run out within the wait, so only the new one can fault the runner;
    // a write that merely outlasts the new value could still finish first when
    // the process stalls.
    [Fact]
    public async Task Apply_OnlyTheAnswerTimeoutChanged_TheTransactionsAnswerUnderTheNewOne()
    {
        Station station = Station("Line1");
        station = station with { Timeouts = station.Timeouts with { Write = TimeSpan.FromSeconds(10) } };
        await _supervisor.ApplyAsync(station, Ct);
        FakePlcSession session = await ArmedSessionAsync(1);

        await _supervisor.ApplyAsync(station with { Timeouts = station.Timeouts with { Write = TimeSpan.FromMilliseconds(50) } }, Ct);
        session.WriteDelay = TimeSpan.FromHours(1);
        session.Set(TestProgram.InputAddress, 5);
        session.Raise(TestProgram.TriggerAddress, (short)1);

        // An answer that cannot be written in time faults the runner, and the
        // station starts over on a new session.
        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2);
    }

    // Applying a revision touches only what changed: a transaction removed is
    // let go and one added is armed, on the same session, while the one left
    // alone keeps its subscription.
    [Fact]
    public async Task Apply_TransactionRemovedAndAdded_TouchesOnlyThose()
    {
        TransactionProgram a = TestTransaction.Create("A");
        await _supervisor.ApplyAsync(TestTransaction.CreateStation("Line1", a, TestTransaction.Create("B", triggerAddress: TriggerB)), Ct);
        FakePlcSession session = await ArmedSessionAsync(2);

        await _supervisor.ApplyAsync(TestTransaction.CreateStation("Line1", a, TestTransaction.Create("C", triggerAddress: "Line/TriggerC")), Ct);

        Assert.Equal(1, session.WatchesMadeTo(TestProgram.TriggerAddress));
        Assert.Equal(2, session.WatchCount);
        Assert.Equal(["A", "C"], Snapshot("Line1")!.Transactions.Select(t => t.Name));
    }

    // A transaction taken away is not just idle: once its run is over nothing
    // holds on to it, so what it used is given back.
    [Fact]
    public async Task Apply_TransactionRemoved_IsReleased()
    {
        TransactionProgram a = TestTransaction.Create("A");
        await _supervisor.ApplyAsync(TestTransaction.CreateStation("Line1", a, TestTransaction.Create("B", triggerAddress: TriggerB)), Ct);
        FakePlcSession session = await ArmedSessionAsync(2);
        await RunOnceAsync(session, TriggerB);

        await _supervisor.ApplyAsync(TestTransaction.CreateStation("Line1", a), Ct);

        WeakReference removed = Assert.Single(session.ListenersOf(TriggerB));

        // A thread on its way out of the run can hold the runner a moment
        // longer, so it is looked for again; one really held never goes.
        await Eventually.TrueAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return !removed.IsAlive;
        });
        Assert.True(Assert.Single(session.ListenersOf(TestProgram.TriggerAddress)).IsAlive);
    }

    // Revising a station that is not connected has nothing to stop; the next
    // connection simply arms the revised set.
    [Fact]
    public async Task Apply_WhileDisconnected_TheNextConnectionArmsTheRevision()
    {
        _plcs.FailuresBeforeSuccess = 3;
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await _supervisor.ApplyAsync(Pair("Line1", slowerB: false), Ct);

        await WaitForConnectionAsync();

        await Eventually.TrueAsync(() => _plcs.Sessions[0].WatchCount == 2);
    }

    // The counters of a restarted station describe a configuration that no
    // longer runs, so the dashboard starts it over from nothing.
    [Fact]
    public async Task Apply_StationWideChange_StartsTheCountersOver()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();
        await RunOnceAsync(_plcs.Sessions[0], TestProgram.TriggerAddress);

        await _supervisor.ApplyAsync(Moved(Station("Line1")), Ct);

        Assert.Equal(0, Snapshot("Line1")!.Transactions[0].Runs);
    }

    // A station applied from a web request must keep running once the
    // request is over and its token is gone.
    [Fact]
    public async Task Apply_OutlivesTheCallersToken()
    {
        using var request = new CancellationTokenSource();
        await _supervisor.ApplyAsync(Station("Line1"), request.Token);
        await WaitForConnectionAsync();

        await request.CancelAsync();
        await Task.Delay(100, Ct);

        Assert.False(_plcs.Sessions[0].IsDisposed);
    }

    // Removing a station, found by name whatever the case, stops it, closes
    // its PLC session and takes it out of the supervisor and of the
    // dashboard's state. A removed station must not go on answering a PLC.
    [Fact]
    public async Task Remove_StopsTheStationAndForgetsIt()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        await _supervisor.RemoveAsync("LINE1", Ct);

        Assert.True(_plcs.Sessions[0].IsDisposed);
        Assert.Null(_supervisor.Find("Line1"));
        Assert.Empty(_state.Snapshot().Stations);
    }

    // Removing a name that is not running does nothing and does not fail, so
    // asking twice, or for a station that never started, does no harm and
    // leaves the others running.
    [Fact]
    public async Task Remove_UnknownStation_DoesNoHarm()
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await WaitForConnectionAsync();

        await _supervisor.RemoveAsync("Nowhere", Ct);

        Assert.NotNull(_supervisor.Find("Line1"));
        Assert.False(_plcs.Sessions[0].IsDisposed);
    }

    // A station that cannot reach its PLC sits in its backoff; stopping must
    // not wait for the backoff to run out.
    [Fact]
    public async Task StopAll_EndsEveryStationPromptly()
    {
        _plcs.FailuresBeforeSuccess = int.MaxValue;
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        await _supervisor.ApplyAsync(Station("Line2"), Ct);
        await Eventually.TrueAsync(() => _plcs.Attempts >= 4);

        await _supervisor.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Empty(_supervisor.Stations);
    }

    // Shutdown waits for the run in flight, and changes can queue up behind
    // it meanwhile. Each must find the supervisor closed and say so, none may
    // start a station, and none may be left waiting for a turn that never
    // comes.
    [Fact]
    public async Task Dispose_ChangesWaitingTheirTurn_AllFailAndStartNothing()
    {
        await RunInFlightAsync(TimeSpan.FromMilliseconds(200));

        Task disposing = _supervisor.DisposeAsync().AsTask();
        Task first = _supervisor.ApplyAsync(Station("Line2"), Ct);
        Task second = _supervisor.RemoveAsync("Line1", Ct);
        await disposing;

        await Assert.ThrowsAsync<ObjectDisposedException>(() => first.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => second.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Empty(_supervisor.Stations);
    }

    // Disposing the supervisor after a stop of every station was begun does
    // not wait for that stop again: whoever began it gave it its deadline
    // (the engine's 75 s), and the process must be free to end past it.
    // Tried with a run held in its procedure for two seconds and the stop
    // begun first. Risk: a service hanging on its way out beyond the
    // deadline until the service manager kills it.
    [Fact]
    public async Task Dispose_AfterAStopWasBegun_DoesNotWaitForItAgain()
    {
        await RunInFlightAsync(TimeSpan.FromSeconds(2));
        Task stopping = _supervisor.StopAllAsync();

        await _supervisor.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1), Ct);

        Assert.False(stopping.IsCompleted);
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _supervisor.DisposeAsync();
        _plcs.Connected.Dispose();
        _executor.Started.Dispose();
    }

    private static readonly string TriggerB = TestController.Address("Line", "TriggerB");

    private static Station Station(string name) => TestTransaction.CreateStation(name, TestTransaction.Create());

    private static Station Moved(Station station) => station with { Plc = station.Plc with { Connection = new TestConnection(Machine: "elsewhere") } };

    // Two transactions on their own triggers; B differs between the two
    // versions only in its execute timeout.
    private static Station Pair(string name, bool slowerB) => TestTransaction.CreateStation(
        name,
        TestTransaction.Create("A"),
        TestTransaction.Create("B", triggerAddress: TriggerB, executeTimeoutMs: slowerB ? 3_000 : 2_000));

    private async Task RunOnceAsync(FakePlcSession session, string trigger)
    {
        await Eventually.TrueAsync(() => session.WatchCount >= 1);
        session.Set(TestProgram.InputAddress, 5);
        session.Raise(trigger, (short)1);
        await Eventually.TrueAsync(() => _state.Snapshot().Stations.Any(station => station.Transactions.Any(t => t.Runs == 1 && t.LastOutcome != RunOutcome.Running)));
        session.Raise(trigger, (short)0);
    }

    private StationSnapshot? Snapshot(string name) =>
        _state.Snapshot().Stations.SingleOrDefault(station => station.Name == name);

    // Line1 connected and armed, with a run held in its stored procedure.
    private async Task<FakePlcSession> RunInFlightAsync(TimeSpan procedureTime)
    {
        await _supervisor.ApplyAsync(Station("Line1"), Ct);
        FakePlcSession session = await ArmedSessionAsync(1);
        _executor.Delay = procedureTime;
        session.Set(TestProgram.InputAddress, 5);
        session.Raise(TestProgram.TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        return session;
    }

    private async Task<FakePlcSession> ArmedSessionAsync(int subscriptions)
    {
        await WaitForConnectionAsync();
        FakePlcSession session = _plcs.Sessions[0];
        await Eventually.TrueAsync(() => session.WatchCount == subscriptions);
        return session;
    }

    private async Task WaitForConnectionAsync()
    {
        Assert.True(await _plcs.Connected.WaitAsync(TimeSpan.FromSeconds(5), Ct), "Station did not connect in time.");
    }
}
