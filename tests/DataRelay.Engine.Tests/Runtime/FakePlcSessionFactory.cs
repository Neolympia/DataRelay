using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Tests.Runtime;

// Hands out FakePlcSessions and remembers each one, so a test can drop a
// connection or inspect what was written through it. FailuresBeforeSuccess
// makes the first N connection attempts fail, to exercise the backoff.
public sealed class FakePlcSessionFactory : IPlcSessionFactory
{
    private readonly object _gate = new();
    private readonly List<FakePlcSession> _sessions = [];

    public int FailuresBeforeSuccess { get; set; }

    // Simulates a factory bug: the first attempts throw something that is
    // not a TransactionException at all.
    public int CrashesBeforeSuccess { get; set; }

    public int Attempts { get; private set; }

    // The first sessions handed out throw when closed.
    public int CloseCrashes { get; set; }

    // The first sessions handed out refuse every watch.
    public int WatchFailures { get; set; }

    // The first sessions handed out throw at every watch something that is
    // not a TransactionException, as a bug would.
    public int WatchCrashes { get; set; }

    // The first sessions handed out are already over, for this reason, and
    // answer all the same, as one whose PLC is no longer trusted does.
    public int LostAtOnce { get; set; }

    // The first sessions handed out never answer a watch, only give it up when
    // it is cancelled.
    public int WatchesHeld { get; set; }

    // Every attempt to connect waits for this before it is counted as done,
    // as with whoever accepts a connection and keeps silent.
    public Func<CancellationToken, Task>? ConnectHold { get; set; }

    public const string LostReason = "The PLC's certificate is no longer trusted.";

    // The most sessions ever open at once, counted as each new one connects.
    // Two stations of the same name must never overlap, so a replacement
    // leaves this at one.
    public int MostOpenAtOnce { get; private set; }

    // Released once per successful connection, so a test can wait for the
    // station to come up instead of sleeping.
    public SemaphoreSlim Connected { get; } = new(0);

    public IReadOnlyList<FakePlcSession> Sessions
    {
        get
        {
            lock (_gate)
            {
                return [.. _sessions];
            }
        }
    }

    public async Task<IPlcSession> ConnectAsync(PlcLink plc, CancellationToken ct)
    {
        if (ConnectHold is { } hold)
        {
            await hold(ct);
        }

        lock (_gate)
        {
            Attempts++;
            if (Attempts <= CrashesBeforeSuccess)
            {
                throw new InvalidOperationException("Nobody translated this one.");
            }

            if (Attempts <= FailuresBeforeSuccess)
            {
                throw new TransactionException(new TransactionError(ErrorCode.PlcConnectFailed, "PLC is off."));
            }

            var session = new FakePlcSession
            {
                CrashesOnClose = _sessions.Count < CloseCrashes,
                WatchFailure = _sessions.Count < WatchFailures ? new TransactionError(ErrorCode.PlcReadFailed, "No such tag.") : null,
                WatchCrash = _sessions.Count < WatchCrashes ? new InvalidOperationException("Nobody translated this one.") : null
            };
            if (_sessions.Count < WatchesHeld)
            {
                session.WatchHold = held => Task.Delay(Timeout.Infinite, held);
            }

            if (_sessions.Count < LostAtOnce)
            {
                session.DropConnection(LostReason);
            }

            _sessions.Add(session);
            MostOpenAtOnce = Math.Max(MostOpenAtOnce, _sessions.Count(open => !open.IsDisposed));
            Connected.Release();
            return session;
        }
    }
}
