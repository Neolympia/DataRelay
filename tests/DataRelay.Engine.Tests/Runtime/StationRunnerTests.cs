using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

public sealed class StationRunnerTests : IDisposable
{
    private static readonly TimeSpan Backoff = TimeSpan.FromMilliseconds(20);

    private readonly FakePlcSessionFactory _plcs = new();
    private readonly FakeProcedureExecutor _executor = new();
    private readonly FixedExecutors _executors;
    private readonly SemaphoreSlim _connectGate = new(16);
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<StationRunner> _runners = [];
    private EngineState _state = null!;
    private LogsTo? _loggers;

    public StationRunnerTests()
    {
        _executors = new FixedExecutors(_executor);
    }

    // Once the PLC session is up, every transaction of the station is armed
    // on it, so a trigger on the PLC starts its procedure. An unarmed
    // transaction would never run and nothing would say so.
    [Fact]
    public async Task Run_ArmsEveryTransactionOnceConnected()
    {
        Task run = Start(TestTransaction.Create());

        await WaitForConnectionAsync();
        FakePlcSession session = _plcs.Sessions[0];
        await Eventually.TrueAsync(() => session.WatchCount == 1);

        session.Set(TestProgram.InputAddress, 5);
        session.Raise(TestProgram.TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _executor.Calls.Count == 1);

        await StopAsync(run);
    }

    // A station whose PLC cannot be reached keeps trying until it connects,
    // however many attempts fail first (a few or many), and never gives up
    // for good: a plant that starts before its PLC must recover by itself.
    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    public async Task Run_PlcUnreachable_KeepsRetrying(int failures)
    {
        _plcs.FailuresBeforeSuccess = failures;
        Task run = Start(TestTransaction.Create(), TimeSpan.FromMilliseconds(1));

        await WaitForConnectionAsync();

        Assert.Equal(failures + 1, _plcs.Attempts);
        await StopAsync(run);
    }

    // Asked to retry now, a station waiting between two attempts tries at
    // once instead of at the end of its wait, even when the request came
    // during the attempt that failed. Risk: after trusting a PLC's
    // certificate, or powering the PLC on, the operator waits up to the
    // longest backoff without knowing whether it worked.
    [Fact]
    public async Task RetryNow_EndsTheWaitBeforeTheNextAttempt()
    {
        _plcs.FailuresBeforeSuccess = 1;
        Task run = Start(TestTransaction.Create(), TimeSpan.FromMinutes(10));
        await Eventually.TrueAsync(() => _plcs.Attempts == 1);

        _runners[0].RetryNow();

        await WaitForConnectionAsync();
        Assert.Equal(2, _plcs.Attempts);
        await StopAsync(run);
    }

    // A request to retry made while the station is connected is spent with
    // that session: after a later drop, the station waits its backoff as
    // always. Risk: a click long past turning into a burst of attempts
    // against a PLC that has just dropped its link.
    [Fact]
    public async Task RetryNow_WhileConnected_DoesNotShortenTheWaitAfterALaterDrop()
    {
        Task run = Start(TestTransaction.Create(), TimeSpan.FromMinutes(10));
        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 1 && _plcs.Sessions[0].WatchCount == 1);

        _runners[0].RetryNow();
        _plcs.Sessions[0].DropConnection();
        await Eventually.TrueAsync(() => _plcs.Sessions[0].IsDisposed);
        await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

        Assert.Equal(1, _plcs.Attempts);
        await StopAsync(run);
    }

    // A station never dies on its own: a connection attempt that throws
    // something nobody foresaw is logged and tried again with the backoff,
    // until one succeeds.
    [Fact]
    public async Task Run_FactoryThrowsSomethingUnexpected_StationSurvivesAndRetries()
    {
        _plcs.CrashesBeforeSuccess = 2;
        Task run = Start(TestTransaction.Create());

        await WaitForConnectionAsync();

        Assert.Equal(3, _plcs.Attempts);
        await StopAsync(run);
    }

    // Past the connection, a failure nobody foresaw must still end in a
    // retry: a station that dies quietly leaves its line without answers.
    [Fact]
    public async Task Serve_SomethingUnexpectedThrows_StationSurvivesAndRetries()
    {
        _plcs.WatchCrashes = 2;
        Task run = Start(TestTransaction.Create());

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 3 && _plcs.Sessions[2].WatchCount == 1);

        Assert.True(_plcs.Sessions[0].IsDisposed);
        Assert.True(_plcs.Sessions[1].IsDisposed);
        await StopAsync(run);
    }

    // A provider that throws while making the station's executor is logged
    // and tried again with the backoff, and the PLC is asked nothing until
    // the executor is made; tried with two such throws. Risk: a station that
    // dies on a provider's bug, or that opens a session on its PLC at every
    // attempt it could not serve.
    [Fact]
    public async Task MakingTheExecutorThrows_IsTriedAgain_BeforeThePlcIsAsked()
    {
        _executors.CrashesBeforeSuccess = 2;
        Task run = Start(TestTransaction.Create());

        await WaitForConnectionAsync();

        Assert.Equal((3, 1), (_executors.Requests, _plcs.Attempts));
        await StopAsync(run);
    }

    // A station whose credential will not serve it shows so, with the
    // credential's reason, asks nothing of its PLC and does not try again by
    // itself; applied again with a credential that serves, it connects.
    // Tried with a wait of ten backoffs in between. Risk: a station opening
    // and closing a session on its PLC every 30 s for nothing, or one an
    // operator cannot tell from a PLC switched off.
    [Fact]
    public async Task AnUnusableCredential_HoldsTheStation_UntilItIsAppliedAgain()
    {
        _executors.Unusable = "The credential 'line' is gone.";
        Station station = TestTransaction.CreateStation(TestTransaction.Create());
        Task run = Start(station);

        await Eventually.TrueAsync(() => _state.Snapshot().Stations.Single() is
        { Status: StationStatus.CredentialUnusable, LastConnectionError: "The credential 'line' is gone." });
        await Task.Delay(Backoff * 10, TestContext.Current.CancellationToken);
        Assert.Equal((1, 0), (_executors.Requests, _plcs.Attempts));

        _executors.Unusable = null;
        await _runners[0].ReviseAsync(station);

        await WaitForConnectionAsync();
        await StopAsync(run);
    }

    // A runner whose stop throws when the session is lost does not end the
    // station: the failure is logged, and the station connects again and
    // arms, whatever was thrown, a cancellation nobody asked for included.
    // Risk: a station whose loop ends on one bad watch, leaving its line
    // without answers until DataRelay restarts.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_StoppingARunnerThrows_StationSurvivesAndReconnects(bool cancellation)
    {
        Task run = Start(TestTransaction.Create());
        await WaitForConnectionAsync();
        await Eventually.TrueAsync(() => _plcs.Sessions[0].WatchCount == 1);

        _plcs.Sessions[0].UnwatchCrash = cancellation ? new OperationCanceledException("The client gave up.") : new InvalidOperationException("Nobody translated this one.");
        _plcs.Sessions[0].DropConnection();

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2 && _plcs.Sessions[1].WatchCount == 1);
        Assert.False(run.IsCompleted);
        await StopAsync(run);
    }

    // A revision whose runner fails to stop starts the station over on a
    // fresh session, which arms the revised set: the runner may still hold
    // its watches. Tried with the one transaction changed. Risk: the old
    // runner and the new one both answering the same start.
    [Fact]
    public async Task Revise_StoppingARunnerThrows_StartsOverOnAFreshSession()
    {
        Task run = Start(TestTransaction.Create());
        await WaitForConnectionAsync();
        await Eventually.TrueAsync(() => _plcs.Sessions[0].WatchCount == 1);

        _plcs.Sessions[0].UnwatchCrash = new InvalidOperationException("Nobody translated this one.");
        await _runners[0].ReviseAsync(TestTransaction.CreateStation(TestTransaction.Create(executeTimeoutMs: 3_000)));

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2 && _plcs.Sessions[1].WatchCount == 1);
        Assert.True(_plcs.Sessions[0].IsDisposed);
        await StopAsync(run);
    }

    // A station keeps the executor it first got through every reconnection,
    // however many times the link drops; tried with the session lost three
    // times, which still asks the factory only once. A credential changed
    // while the station runs would otherwise take effect at whatever moment
    // the PLC's link happened to drop, and a wrong value could stop the line
    // days after it was saved, with nobody having asked for the change.
    [Fact]
    public async Task Reconnecting_KeepsTheExecutorTheStationStartedWith()
    {
        Task run = Start(TestTransaction.Create());

        for (int lost = 1; lost <= 3; lost++)
        {
            int session = lost;
            await Eventually.TrueAsync(() => _plcs.Sessions.Count == session && _plcs.Sessions[session - 1].WatchCount == 1);
            _plcs.Sessions[session - 1].DropConnection();
        }

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 4 && _plcs.Sessions[3].WatchCount == 1);
        Assert.Equal(1, _executors.Requests);
        await StopAsync(run);
    }

    // A failure while closing a lost session does not end the station: it
    // still reconnects and arms again. A station that dies on a bad close
    // leaves its line without answers.
    [Fact]
    public async Task Run_ClosingASessionThrows_StationSurvivesAndReconnects()
    {
        _plcs.CloseCrashes = 1;
        Task run = Start(TestTransaction.Create());
        await WaitForConnectionAsync();

        _plcs.Sessions[0].DropConnection();

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2 && _plcs.Sessions[1].WatchCount == 1);
        await StopAsync(run);
    }

    // When the PLC session is lost the station opens a new one and arms its
    // transactions on it again, because subscriptions do not survive the
    // session that held them.
    [Fact]
    public async Task Run_SessionLost_ReconnectsAndRearms()
    {
        Task run = Start(TestTransaction.Create());
        await WaitForConnectionAsync();

        _plcs.Sessions[0].DropConnection();
        await WaitForConnectionAsync();

        Assert.Equal(2, _plcs.Sessions.Count);
        await Eventually.TrueAsync(() => _plcs.Sessions[1].WatchCount == 1);
        await StopAsync(run);
    }

    // While a station waits to connect again after its session ended, its
    // status shows the reason the session gave, whatever it is, not a fixed
    // "session lost": tried with the reason of a certificate whose trust was
    // taken away, and a wait of a minute so the reason stays in view. Risk:
    // an operator who reads a choice made in the studio as a broken link.
    [Fact]
    public async Task Run_SessionEnded_ShowsTheSessionsReasonWhileWaiting()
    {
        Task run = Start(TestTransaction.Create(), TimeSpan.FromMinutes(1));
        await WaitForConnectionAsync();

        _plcs.Sessions[0].DropConnection("The PLC's certificate is no longer trusted.");

        await Eventually.TrueAsync(() => _state.Snapshot().Stations.Single() is
        { Status: StationStatus.Waiting, LastConnectionError: "The PLC's certificate is no longer trusted." });
        await StopAsync(run);
    }

    // A session that is over before its transactions are armed arms none of
    // them, though it still answers, and the station says why. Risk: a PLC
    // whose trust was taken away while the station was connecting starting
    // one more run.
    [Fact]
    public async Task Run_SessionOverBeforeArming_WatchesNothing()
    {
        _plcs.LostAtOnce = 1;

        Task run = Start(TestTransaction.Create(), TimeSpan.FromMinutes(1));

        await Eventually.TrueAsync(() => _state.Snapshot().Stations.Single() is
        { Status: StationStatus.Waiting, LastConnectionError: FakePlcSessionFactory.LostReason });
        Assert.Throws<InvalidOperationException>(() => _plcs.Sessions[0].OverclockOf("Line/Trigger"));
        await StopAsync(run);
    }

    // What the session warns of reaches the station's status, and only from
    // the session the station serves: after a reconnection the station starts
    // from no warning and the old session can no longer add one. Risk: a
    // station working less well shown as healthy, or one shown warned because
    // of a session already closed. Tried with a warning from the first
    // session, then another from it after the second one connected.
    [Fact]
    public async Task Run_SessionWarnings_ShowOnTheStationForItsSessionOnly()
    {
        Task run = Start(TestTransaction.Create());
        await WaitForConnectionAsync();
        var warning = new PlcWarning("warning.test", new Dictionary<string, object> { ["count"] = 300 });

        _plcs.Sessions[0].Warn(warning);
        Assert.Equal([warning], _state.Snapshot().Stations.Single().Warnings);

        _plcs.Sessions[0].DropConnection();
        await WaitForConnectionAsync();
        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2);
        _plcs.Sessions[0].Warn(warning with { Code = "warning.late" });

        Assert.Empty(_state.Snapshot().Stations.Single().Warnings);
        await StopAsync(run);
    }

    // When a runner cannot write its answer to the PLC the station treats the
    // session as unusable and starts over with a fresh one, rather than leave
    // the PLC waiting for an answer that will never come.
    [Fact]
    public async Task Run_RunnerCannotAnswerThePlc_Reconnects()
    {
        Task run = Start(TestTransaction.Create(withOutput: false));
        await WaitForConnectionAsync();
        FakePlcSession first = _plcs.Sessions[0];
        await Eventually.TrueAsync(() => first.WatchCount == 1);

        // Every write fails, so the handshake cannot be written: the runner
        // faults and the station must start over with a fresh session.
        first.WriteFailure = new TransactionError(ErrorCode.PlcWriteFailed, "Link down");
        first.Raise(TestProgram.TriggerAddress, (short)1);

        await WaitForConnectionAsync();
        Assert.Equal(2, _plcs.Sessions.Count);
        await StopAsync(run);
    }

    // Stopping a station ends it without waiting for the backoff between
    // connection attempts to run out, so a shutdown or a removal is not held
    // up by a PLC that is down.
    [Fact]
    public async Task Run_Stopping_EndsPromptlyEvenWhileBackingOff()
    {
        _plcs.FailuresBeforeSuccess = int.MaxValue;
        Task run = Start(TestTransaction.Create());
        await Eventually.TrueAsync(() => _plcs.Attempts >= 2);

        await StopAsync(run);
    }

    // Whatever keeps a station from serving, its reason shows on the station
    // while it waits to try again: the PLC refusing the connection, a
    // factory throwing what nobody foresaw, a failure while serving, a
    // transaction its session cannot arm. Risk: a station down for hours
    // with nothing on the dashboard saying why.
    [Theory]
    [InlineData("refused", "PLC is off.")]
    [InlineData("crashed", "Nobody translated this one.")]
    [InlineData("serving", "Nobody translated this one.")]
    [InlineData("arming", "No such tag.")]
    public async Task WhatKeepsAStationFromServing_ShowsOnIt(string how, string reason)
    {
        switch (how)
        {
            case "refused": _plcs.FailuresBeforeSuccess = int.MaxValue; break;
            case "crashed": _plcs.CrashesBeforeSuccess = int.MaxValue; break;
            case "serving": _executors.CrashesBeforeSuccess = int.MaxValue; break;
            default: _plcs.WatchFailures = int.MaxValue; break;
        }

        Task run = Start(TestTransaction.Create());

        await Eventually.TrueAsync(() => _state.Snapshot().Stations.Single().LastConnectionError == reason);
        await StopAsync(run);
    }

    // Stopped before they are disposed, in case a test failed before it
    // stopped its own.
    public void Dispose()
    {
        _stopping.Cancel();
        foreach (StationRunner runner in _runners)
        {
            runner.Dispose();
        }

        _loggers?.Dispose();
        _connectGate.Dispose();
        _stopping.Dispose();
        _plcs.Connected.Dispose();
        _executor.Started.Dispose();
    }

    // A station takes a turn at the gate that staggers connections before it
    // connects and gives the turn back once it has: with the gate at 16 turns
    // the count is 16 again when the station is connected and armed. A turn
    // never taken would raise the count above what the gate was made with,
    // and one never given back would lower it, until no station could connect.
    // Risk: a gate that does not stagger anything, or that locks every
    // station out after the first few.
    [Fact]
    public async Task Connecting_TakesATurnAtTheGate_AndGivesItBack()
    {
        Task run = Start(TestTransaction.Create());

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 1 && _plcs.Sessions[0].WatchCount == 1);

        Assert.Equal(16, _connectGate.CurrentCount);
        await StopAsync(run);
    }

    // A PLC that accepts the connection and keeps silent gives its turn at the
    // gate back while the attempt still waits for it, and a stop still ends
    // the attempt. Risk: as many such PLCs as there are turns keeping every
    // other station from connecting.
    [Fact]
    public async Task ConnectingToASilentPlc_GivesTheTurnBack_WhileItWaits()
    {
        bool waiting = false;
        _plcs.ConnectHold = async ct =>
        {
            waiting = true;
            await Task.Delay(Timeout.Infinite, ct);
        };
        Task run = Start(TestTransaction.CreateStation(TestTransaction.Create()), waits: new StationWaits { ConnectTurn = TimeSpan.FromMilliseconds(300) });

        await Eventually.TrueAsync(() => waiting);
        Assert.Equal(15, _connectGate.CurrentCount);
        await Eventually.TrueAsync(() => _connectGate.CurrentCount == 16);

        Assert.Equal((StationStatus.Connecting, 0), (_state.Snapshot().Stations.Single().Status, _plcs.Attempts));
        await StopAsync(run);
    }

    // A change to a station whose PLC keeps its session and does not answer
    // the arming is made all the same, after a wait with an end: the arming
    // is given up, the station says why, and starts over with the change.
    // Risk: one slow PLC holding this change, and behind it every change to
    // every other station, for as long as it likes.
    [Fact]
    public async Task Revise_WhileThePlcDoesNotAnswerTheArming_IsMadeAllTheSame()
    {
        _plcs.WatchesHeld = 1;
        var log = new RecordingLogger();
        Task run = Start(
            TestTransaction.CreateStation(TestTransaction.Create()),
            loggers: _loggers = new LogsTo(log),
            waits: new StationWaits { ArmingPatience = TimeSpan.FromMilliseconds(100) });
        await WaitForConnectionAsync();
        Station revised = TestTransaction.CreateStation(TestTransaction.Create(executeTimeoutMs: 3_000));

        await _runners[0].ReviseAsync(revised).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Same(revised, _runners[0].Station);
        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2 && _plcs.Sessions[1].WatchCount == 1);
        Assert.True(_plcs.Sessions[0].IsDisposed);
        Assert.Contains(log.Messages, message => message.Contains("took too long to answer", StringComparison.Ordinal));
        await StopAsync(run);
    }

    // A change that the PLC at work does not answer ends too, and the station
    // starts over on a fresh session, which arms the changed set. Risk: the
    // same as for a station still being armed, at the moment a change is most
    // often made.
    [Fact]
    public async Task Revise_WhileThePlcStopsAnswering_StartsOverOnAFreshSession()
    {
        Task run = Start(
            TestTransaction.CreateStation(TestTransaction.Create()),
            waits: new StationWaits { RevisionArming = TimeSpan.FromMilliseconds(100) });
        await WaitForConnectionAsync();
        await Eventually.TrueAsync(() => _plcs.Sessions[0].WatchCount == 1);
        _plcs.Sessions[0].WatchHold = ct => Task.Delay(Timeout.Infinite, ct);

        await _runners[0].ReviseAsync(TestTransaction.CreateStation(TestTransaction.Create(executeTimeoutMs: 3_000)))
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 2 && _plcs.Sessions[1].WatchCount == 1);
        await StopAsync(run);
    }

    // The wait before each new attempt doubles while a connection comes to
    // nothing and starts over once a session has been armed: a station whose
    // sessions fail twice before arming waits the initial time, then twice it,
    // and after a session that did arm and was then lost waits the initial
    // time again, not the next of the doubling. Tried with an initial wait of
    // 4 ms, two sessions failing to arm, by a crash or by the PLC refusing a
    // watch, and a third lost after arming. Risk: a station that waited ever
    // longer after a PLC that had been well for days dropped once, or that
    // hammered a PLC refusing it at the shortest wait.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWaitBeforeReconnecting_Doubles_AndStartsOverAfterASessionThatArmed(bool watchRefused)
    {
        var log = new RecordingLogger();
        if (watchRefused)
        {
            _plcs.WatchFailures = 2;
        }
        else
        {
            _plcs.WatchCrashes = 2;
        }

        _loggers = new LogsTo(log);
        Task run = Start(TestTransaction.Create(), TimeSpan.FromMilliseconds(4), _loggers);

        await Eventually.TrueAsync(() => _plcs.Sessions.Count == 3 && _plcs.Sessions[2].WatchCount == 1);
        _plcs.Sessions[2].DropConnection();
        await Eventually.TrueAsync(() => Delays(log).Count == 3);

        Assert.Equal(["00:00:00.0040000", "00:00:00.0080000", "00:00:00.0040000"], Delays(log));
        await StopAsync(run);
    }

    // The waits the station logged before reconnecting, as written.
    private static List<string> Delays(RecordingLogger log) =>
    [
        .. log.Events.Zip(log.Messages).Where(entry => entry.First == 4005).Select(entry => entry.Second[(entry.Second.LastIndexOf(' ') + 1)..].TrimEnd('.'))
    ];

    // A logger factory that hands every category the one logger it was given.
    private sealed class LogsTo(RecordingLogger log) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => log;

        public void Dispose()
        {
        }
    }

    private Task Start(TransactionProgram transaction, TimeSpan? backoff = null, ILoggerFactory? loggers = null) =>
        Start(TestTransaction.CreateStation(transaction), backoff, loggers);

    private Task Start(Station station, TimeSpan? backoff = null, ILoggerFactory? loggers = null, StationWaits? waits = null)
    {
        _state = new EngineState([station]);
        var runner = new StationRunner(
            station,
            _plcs,
            _executors,
            _state,
            _connectGate,
            loggers ?? NullLoggerFactory.Instance,
            (waits ?? new StationWaits()) with { Backoff = backoff ?? Backoff });
        _runners.Add(runner);
        return runner.RunAsync(_stopping.Token);
    }

    private async Task StopAsync(Task run)
    {
        await _stopping.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private Task WaitForConnectionAsync()
    {
        return _plcs.Connected.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)
            .ContinueWith(t => Assert.True(t.Result, "Station did not connect in time."), TaskScheduler.Default);
    }
}
