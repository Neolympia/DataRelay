using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs.Reading;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Stations;

// The PLCs of the saved stations, for the transaction editor to pick tags
// from. Each PLC is the one its saved file names, read as a draft: a station
// whose transactions are half written still has a PLC to browse. Every
// station is its own entry, even when two name the same endpoint, since
// their security policies may differ. How long each question may take is
// the protocol's to say.
public sealed class PlcBrowsing(StationFolder folder, PlcProtocols protocols, PieceCatalog catalog, AuditLog audit, LogAliases aliases, TimeProvider time)
{
    // How long a PLC's check is shared among whoever asks for the list, so
    // that many open pages, or a client asking without pause, open no more
    // connections than one page does. Shorter than the time between two
    // checks of a page, so each one finds a new answer.
    public static readonly TimeSpan SharedFor = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Check> _checks = new(StringComparer.OrdinalIgnoreCase);

    // Every PLC is checked at once, so the list takes as long as the slowest
    // check, never their sum.
    public async Task<IReadOnlyList<PlcEntry>> ListAsync(CancellationToken ct)
    {
        IReadOnlyList<string> ids = folder.Ids();
        lock (_lock)
        {
            foreach (string gone in _checks.Keys.Except(ids, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                _checks.Remove(gone);
            }
        }

        return await Task.WhenAll(ids.Select(id => EntryAsync(id, ct)));
    }

    public async Task<BrowseAnswer> ChildrenAsync(string id, string? address, CancellationToken ct)
    {
        (BrowseStatus refused, PlcLink? plc) = await LinkAsync(id, ct);
        if (plc is null)
        {
            return new BrowseAnswer(refused);
        }

        if (protocols.BrowserFor(plc) is not { } browser)
        {
            return new BrowseAnswer(BrowseStatus.NotBrowsable);
        }

        // A level lists no more than a transaction could ever name.
        PlcBrowse? browse = await WithinWaitAsync(
            browser.BrowseWait,
            token => browser.ChildrenAsync(plc, string.IsNullOrWhiteSpace(address) ? null : address, ProgramParser.MaxTags, token),
            ct);
        return browse switch
        {
            null => new BrowseAnswer(BrowseStatus.TimedOut),
            PlcChildren children => new BrowseAnswer(BrowseStatus.Found, children),
            PlcUnreachable unreachable => new BrowseAnswer(BrowseStatus.Unreachable, Detail: unreachable.Detail),
            _ => new BrowseAnswer(BrowseStatus.NodeUnknown)
        };
    }

    // The probes are writes the PLC refuses, yet writes all the same: the
    // log holds who asked, of which station and variable, before the first
    // is sent, and after it what came of it and how many went out, even when
    // the PLC did not answer in time or the asker went away. When that second
    // entry cannot be written, the failure goes to the caller in place of the
    // answer, as for any change the log cannot hold.
    public async Task<LengthAnswer> StringLengthAsync(string id, string address, AuditActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(address);

        (BrowseStatus refused, PlcLink? plc) = await LinkAsync(id, ct);
        if (plc is null)
        {
            return new LengthAnswer(refused);
        }

        if (protocols.LengthProbeFor(plc) is not { } probe)
        {
            return new LengthAnswer(BrowseStatus.LengthNotOffered);
        }

        AuditEntry asked = await audit.RecordAsync(new AuditRecord(AuditAction.StringLengthAsked, actor, id, Detail: address), ct);
        LengthAnswer? answer = null;
        int sent = 0;
        try
        {
            PlcBrowse? found = await WithinWaitAsync(probe.Wait, token => probe.StringLengthAsync(plc, address, () => Interlocked.Increment(ref sent), token), ct);
            answer = found switch
            {
                null => new LengthAnswer(BrowseStatus.TimedOut, Probes: Volatile.Read(ref sent)),
                PlcStringLength length => new LengthAnswer(BrowseStatus.Found, length.Length, length.Probes),
                PlcLengthUnknown unknown => new LengthAnswer(Failed(unknown.Failure), Probes: unknown.Probes, Detail: unknown.Detail),
                PlcUnreachable unreachable => new LengthAnswer(BrowseStatus.Unreachable, Probes: Volatile.Read(ref sent), Detail: unreachable.Detail),
                _ => new LengthAnswer(BrowseStatus.NodeUnknown, Probes: Volatile.Read(ref sent))
            };
            return answer;
        }
        finally
        {
            await audit.RecordAsync(
                new AuditRecord(AuditAction.StringLengthAnswered, actor, id, Detail: Describe(answer, Volatile.Read(ref sent)), Refers: asked.Sequence),
                CancellationToken.None);
        }
    }

    private static BrowseStatus Failed(PlcLengthFailure failure) => failure switch
    {
        PlcLengthFailure.NotAString => BrowseStatus.NotAString,
        PlcLengthFailure.NotWritable => BrowseStatus.NotWritable,
        PlcLengthFailure.Written => BrowseStatus.Written,
        _ => BrowseStatus.LengthUnanswered
    };

    private static string Describe(LengthAnswer? answer, int sent) => answer?.Status switch
    {
        null => $"Abandoned before the PLC answered; probes sent: {sent}",
        BrowseStatus.Found => $"{answer.Length} characters; probes sent: {answer.Probes}",
        _ when answer.Detail is { } detail => $"{answer.Status}: {detail}; probes sent: {answer.Probes}",
        _ => $"{answer.Status}; probes sent: {answer.Probes}"
    };

    // The station's saved file, read as a draft, and the PLC it names;
    // without them, why not.
    private async Task<(BrowseStatus Refused, PlcLink? Plc)> LinkAsync(string id, CancellationToken ct)
    {
        string? text = StationId.IsValid(id) ? await folder.ReadAsync(id, ct) : null;
        if (text is null)
        {
            return (BrowseStatus.NoStation, null);
        }

        return LinkIn(StationReader.Read(text)) is { } plc ? (BrowseStatus.Found, plc) : (BrowseStatus.NoLink, null);
    }

    // The default (null, false) when the protocol's wait ran out; the
    // caller's own cancellation goes on up.
    private static async Task<T?> WithinWaitAsync<T>(TimeSpan wait, Func<CancellationToken, Task<T>> ask, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait);
        try
        {
            return await ask(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return default;
        }
    }

    // A PLC whose protocol cannot browse it is told apart from one the file
    // does not name: its link is right, and nothing in the file would mend it.
    // An endpoint that does not answer within the wait is unreachable: the
    // panel shows it so and asks again on its next check.
    private async Task<PlcEntry> EntryAsync(string id, CancellationToken ct)
    {
        string? text = await folder.ReadAsync(id, ct);
        StationConfig? config = StationReader.Read(text);
        PlcState state = LinkIn(config) is not { } plc ? PlcState.NoLink
            : protocols.BrowserFor(plc) is not { } browser ? PlcState.NotBrowsable
            : await IsReachableAsync(id, text!, plc, browser).WaitAsync(ct) ? PlcState.Reachable
            : PlcState.Unreachable;

        return new PlcEntry(id, config?.Name, PlcLinkParser.AddressWritten(config?.Plc, catalog), state);
    }

    // Not under the caller's cancellation: others may be waiting for the same
    // answer. A station saved again is checked again.
    private Task<bool> IsReachableAsync(string id, string text, PlcLink plc, IPlcBrowser browser)
    {
        lock (_lock)
        {
            if (!_checks.TryGetValue(id, out Check? last) || last.Text != text || last.Answer.IsFaulted || time.GetElapsedTime(last.At) >= SharedFor)
            {
                last = new Check(text, time.GetTimestamp(), Task.Run(() => WithinWaitAsync(browser.ReachWait, token => browser.IsReachableAsync(plc, token), CancellationToken.None)));
                _checks[id] = last;
            }

            return last.Answer;
        }
    }

    // A saved station's PLC may be one no start has seen: its names are known
    // to the aliases before it is asked, since the protocol's library writes
    // them in its own errors.
    private PlcLink? LinkIn(StationConfig? config)
    {
        PlcLink? plc = config is null ? null : StationParser.ParsePlcLink(config, catalog);
        aliases.Know(plc?.Connection.Names ?? []);
        return plc;
    }

    // The check of the PLC a station's file named, and when it was asked, by a
    // count no change of the computer's clock moves.
    private sealed record Check(string Text, long At, Task<bool> Answer);
}
