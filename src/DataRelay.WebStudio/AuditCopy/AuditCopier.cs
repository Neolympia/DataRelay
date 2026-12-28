using System.Net.Sockets;
using System.Security.Authentication;
using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.AuditCopy;

// Copies every entry of the audit log to a syslog server on another machine:
// the log's hashes carry no key, so only a copy out of reach of whoever writes
// to this folder catches a rewritten chain or a deleted file.
//
// The log itself is the queue. Nothing that records an entry waits on the
// server: while it is down changes go on being recorded and made, and the
// entries follow when it returns. Until then those entries can still be
// altered unnoticed, which is why the page warns and the log itself notes the
// interruption. Every entry is sent at least once, none is ever given up on.
public sealed partial class AuditCopier(
    AuditLog audit,
    AuditCopySettings settings,
    AuditCopyProgress progress,
    AuditCopyTiming timing,
    TimeProvider clock,
    LogAliases aliases,
    ILogger<AuditCopier> logger) : BackgroundService
{
    private AuditCopyProgress.Mark _mark = new(0, Interrupted: false, Newest: null);

    // The highest entry taken for arrived. A loss goes back from here and not
    // from the mark, so that connections lost one after another do not walk
    // the mark down to the first entry.
    private long _arrived;

    // The last entry written on this connection, or left out as arrived.
    private long _sent;

    // Written and not yet taken for arrived, oldest first, with when.
    private readonly Queue<(DateTimeOffset At, long Sequence)> _underway = new();

    // Since when the copy has not held, null while it does; and the wait
    // before the next attempt.
    private DateTimeOffset? _lostAt;
    private TimeSpan _retry;

    // This connection has stayed open long enough for the outage to be over.
    private bool _held;

    private volatile AuditCopyStatus _status = AuditCopyStatus.Off;

    public AuditCopyStatus Status => _status;

    // An exception leaving here would stop the whole application, the engine
    // with it, so a fault nobody foresaw only stops the copy until the next
    // attempt: a copy is never worth a plant's production. One that comes while
    // the service stops is the stop itself: on Linux a name being looked up
    // ends with its own error, not as cancelled, and leaving here it would make
    // the whole program end as failed.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CopyOrWaitAsync(stoppingToken);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Failed(logger, ex);
                _status = new AuditCopyStatus(AuditCopyState.Lost, AuditCopyProblem.Local, clock.GetUtcNow(), _mark.Sequence);
                await Task.Delay(timing.LastRetry, clock, stoppingToken);
            }
        }
    }

    private async Task CopyOrWaitAsync(CancellationToken ct)
    {
        Task changed = settings.NextChange;
        if (settings.Current is { } target)
        {
            await CopyAsync(target, changed, ct);
        }
        else
        {
            _status = settings.Unreadable
                ? new AuditCopyStatus(AuditCopyState.Lost, AuditCopyProblem.Settings, clock.GetUtcNow(), 0)
                : AuditCopyStatus.Off;
            await changed.WaitAsync(ct);
        }
    }

    // Until the settings change. Connections come and go in here; only the
    // service's stopping gets out as an exception.
    private async Task CopyAsync(AuditCopyTarget target, Task changed, CancellationToken ct)
    {
        // Known before any failure to reach it is logged: a socket's or TLS's
        // error names the host alone.
        aliases.Know([target.Host, target.Destination]);
        _mark = progress.Read(target);
        _arrived = _mark.Sequence;
        _status = new AuditCopyStatus(AuditCopyState.Connecting, null, null, _mark.Sequence);
        _lostAt = null;
        _retry = timing.FirstRetry;

        while (!changed.IsCompleted)
        {
            bool settled = false;
            try
            {
                await using SyslogConnection connection = await SyslogConnection.OpenAsync(target, timing, clock, ct);
                await SettleAsync(connection, ct);
                settled = true;
                _sent = _mark.Sequence;
                _underway.Clear();
                _held = false;
                _status = new AuditCopyStatus(AuditCopyState.Copying, null, null, _mark.Sequence);
                await SendAsync(target, connection, changed, ct);
                return;
            }
            catch (Exception ex) when (IsLoss(ex) && !ct.IsCancellationRequested)
            {
                AuditCopyProblem problem = ProblemOf(ex);
                if (_lostAt is null)
                {
                    Log.Lost(logger, target.Destination, ex);
                }

                _lostAt ??= clock.GetUtcNow();
                if (settled)
                {
                    // Saved at once: what is to go again must not depend on
                    // this process living until the next connection.
                    TakeForArrived();
                    _mark = _mark with { Sequence = Math.Max(0, _arrived - timing.ResentAfterLoss) };
                    SaveProgressIfPossible(target);
                }

                _status = new AuditCopyStatus(AuditCopyState.Lost, problem, _lostAt, _mark.Sequence);
                await NoteInterruptedAsync(target, problem, _lostAt.Value, ct);
            }

            await Task.WhenAny(Task.Delay(UntilNextAttempt(_retry, _lostAt), clock, ct), changed);
            ct.ThrowIfCancellationRequested();
            _retry = _retry * 2 < timing.LastRetry ? _retry * 2 : timing.LastRetry;
        }
    }

    // A server that takes the connection and closes it at once, because it
    // refuses this client or is shutting down, has not come back.
    private async Task SettleAsync(SyslogConnection connection, CancellationToken ct)
    {
        await Task.WhenAny(Task.Delay(timing.Settling, clock, ct), connection.Closed);
        ct.ThrowIfCancellationRequested();
        ThrowIfClosed(connection);
    }

    // Retries grow further apart, but one falls exactly when the interruption
    // is due to be noted, since only a failed attempt can note it.
    private TimeSpan UntilNextAttempt(TimeSpan wait, DateTimeOffset? lostAt)
    {
        if (_mark.Interrupted || lostAt is null)
        {
            return wait;
        }

        TimeSpan untilNote = lostAt.Value + timing.InterruptedAfter - clock.GetUtcNow();
        return untilNote > TimeSpan.Zero && untilNote < wait ? untilNote : wait;
    }

    // A fresh reader for each connection, since what was already read may
    // need sending again. Leaving, one more read: the entry saying the copy
    // was stopped or moved is written just before the settings change, and
    // this server should be told too.
    private async Task SendAsync(AuditCopyTarget target, SyslogConnection connection, Task changed, CancellationToken ct)
    {
        DateTimeOffset holdsAt = clock.GetUtcNow() + timing.InterruptedAfter;
        AuditTail tail = audit.NewTail();
        var against = new CopiedLog(_mark.Newest, audit.IsArchivedWhole);
        while (!changed.IsCompleted)
        {
            await NoteHeldAsync(target, holdsAt, ct);
            Task recorded = audit.NextRecorded;
            IReadOnlyList<AuditLogLine> lines = await tail.ReadAsync(ct);
            if (tail.Cut || !against.StillHolds(lines))
            {
                await NoteLogShorterAsync(target, against.Highest, ct);
                tail = audit.NewTail();
                against = new CopiedLog(null, audit.IsArchivedWhole);
                continue;
            }

            if (lines.Count == 0)
            {
                await WaitAsync(Task.WhenAny(recorded, changed, connection.Closed), holdsAt, ct);
                if (TakeForArrived())
                {
                    SaveProgressIfPossible(target);
                }
            }
            else
            {
                await WriteAsync(target, connection, lines, ct);
            }

            ThrowIfClosed(connection);
        }

        await WriteAsync(target, connection, await tail.ReadAsync(ct), ct);
    }

    // Until something happens, or time alone changes something: the outage is
    // over, or an entry sent can be taken for arrived.
    private async Task WaitAsync(Task happens, DateTimeOffset holdsAt, CancellationToken ct)
    {
        DateTimeOffset? due = _held ? null : holdsAt;
        if (_underway.TryPeek(out (DateTimeOffset At, long _) oldest) && (due is null || oldest.At + timing.ArrivedAfter < due))
        {
            due = oldest.At + timing.ArrivedAfter;
        }

        if (due is null)
        {
            await happens.WaitAsync(ct);
            return;
        }

        using var over = CancellationTokenSource.CreateLinkedTokenSource(ct);
        TimeSpan left = due.Value - clock.GetUtcNow();
        await Task.WhenAny(happens, Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero, clock, over.Token));
        await over.CancelAsync();
        ct.ThrowIfCancellationRequested();
    }

    // An outage is over once a connection has stayed open as long as it takes
    // one to be noted: a server, or whoever stands between, that keeps
    // dropping connections soon after taking them is one long outage, not a
    // hundred short ones nobody is told of.
    private async Task NoteHeldAsync(AuditCopyTarget target, DateTimeOffset holdsAt, CancellationToken ct)
    {
        if (!_held && clock.GetUtcNow() >= holdsAt)
        {
            _held = true;
            _lostAt = null;
            _retry = timing.FirstRetry;
            await NoteResumedAsync(target, ct);
        }
    }

    // True when the mark moved on.
    private bool TakeForArrived()
    {
        DateTimeOffset before = clock.GetUtcNow() - timing.ArrivedAfter;
        long arrived = _arrived;
        while (_underway.TryPeek(out (DateTimeOffset At, long Sequence) oldest) && oldest.At <= before)
        {
            _underway.Dequeue();
            _arrived = Math.Max(_arrived, oldest.Sequence);
        }

        _mark = _mark with { Sequence = Math.Max(_mark.Sequence, _arrived) };
        return _arrived > arrived;
    }

    private async Task WriteAsync(AuditCopyTarget target, SyslogConnection connection, IReadOnlyList<AuditLogLine> lines, CancellationToken ct)
    {
        foreach (AuditLogLine[] chunk in lines.Where(line => line.Sequence > _sent).Chunk(timing.MostLinesAtOnce))
        {
            ThrowIfClosed(connection);
            await connection.WriteAsync(Framed(chunk), ct);
            _sent = chunk[^1].Sequence;
            _underway.Enqueue((clock.GetUtcNow(), _sent));
            if (_sent > (_mark.Newest?.Sequence ?? 0))
            {
                _mark = _mark with { Newest = new AuditCopyProgress.Sent(_sent, chunk[^1].Hash) };
            }

            TakeForArrived();
            SaveProgressIfPossible(target);
            _status = _status with { CopiedThrough = _sent };
            if (chunk.Length == timing.MostLinesAtOnce)
            {
                await Task.Delay(timing.RestBetweenChunks, clock, ct);
            }
        }
    }

    private static void ThrowIfClosed(SyslogConnection connection)
    {
        if (connection.Closed.IsCompleted)
        {
            throw new IOException("The syslog server closed the connection.");
        }
    }

    // One write per chunk: a write per line would be a TLS record and a
    // network packet per line.
    private static byte[] Framed(AuditLogLine[] lines) =>
        [.. lines.SelectMany(line => SyslogMessage.Framed(line, Environment.MachineName))];

    // The log no longer holds what the server does: its newest lines or its
    // files were removed, or an old backup was restored. New entries may carry
    // numbers already sent, and nothing tells which: the log goes again as it
    // now stands. That is also exactly what the copy exists to reveal, so the
    // log says so.
    private async Task NoteLogShorterAsync(AuditCopyTarget target, long highest, CancellationToken ct)
    {
        long sent = _mark.Newest?.Sequence ?? 0;
        _mark = _mark with { Sequence = 0, Newest = null };
        _arrived = 0;
        _sent = 0;
        _underway.Clear();
        SaveProgressIfPossible(target);
        _status = _status with { CopiedThrough = 0 };
        await TryNoteAsync(AuditAction.AuditCopyLogShorter, target, $"Entry {sent}, copied already, is no longer in the log, which now reaches entry {highest}.", ct);
    }

    // A short interruption, a server restarted, is not worth an entry in a log
    // kept for good; one that lasts is. If the note cannot be written, the
    // next attempt tries again.
    private async Task NoteInterruptedAsync(AuditCopyTarget target, AuditCopyProblem problem, DateTimeOffset lostAt, CancellationToken ct)
    {
        if (!_mark.Interrupted && clock.GetUtcNow() - lostAt >= timing.InterruptedAfter
            && await TryNoteAsync(AuditAction.AuditCopyInterrupted, target, problem.ToString(), ct))
        {
            _mark = _mark with { Interrupted = true };
            SaveProgressIfPossible(target);
        }
    }

    private async Task NoteResumedAsync(AuditCopyTarget target, CancellationToken ct)
    {
        if (_mark.Interrupted && await TryNoteAsync(AuditAction.AuditCopyResumed, target, null, ct))
        {
            _mark = _mark with { Interrupted = false };
            SaveProgressIfPossible(target);
        }
    }

    private async Task<bool> TryNoteAsync(AuditAction action, AuditCopyTarget target, string? detail, CancellationToken ct)
    {
        try
        {
            await audit.RecordAsync(new AuditRecord(action, new AuditActor(null, AuditActor.DataRelay, null), target.Destination, Detail: detail), ct);
            return true;
        }
        catch (AuditUnavailableException)
        {
            return false;
        }
    }

    private void SaveProgressIfPossible(AuditCopyTarget target)
    {
        try
        {
            progress.Save(target, _mark);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only what was sent since the last save goes again at the next
            // start: nothing is lost, and it is no reason to stop copying.
        }
    }

    private static bool IsLoss(Exception ex) =>
        ex is IOException or SocketException or AuthenticationException or TimeoutException or AuditUnavailableException;

    private static AuditCopyProblem ProblemOf(Exception ex) => ex switch
    {
        AuthenticationException => AuditCopyProblem.Certificate,
        AuditUnavailableException => AuditCopyProblem.Local,
        _ => AuditCopyProblem.Unreachable
    };

    private static partial class Log
    {
        [LoggerMessage(6210, LogLevel.Warning, "The audit log is not reaching the syslog server {Destination}; DataRelay keeps trying and will send what is missing.")]
        public static partial void Lost(ILogger logger, string destination, Exception exception);

        [LoggerMessage(6211, LogLevel.Error, "Copying the audit log failed unexpectedly; DataRelay will try again.")]
        public static partial void Failed(ILogger logger, Exception exception);
    }
}
