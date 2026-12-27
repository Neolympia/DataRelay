using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Stations;

// The stations as the page shows them, offline and online: the list, one
// station's detail, and what applying its file would change. It reads only;
// every change goes through StationEditor.
public sealed class StationOverview(StationFolder folder, OnlineStations online, DraftApprovals approvals, PieceCatalog catalog)
{
    private readonly StationChecks _checks = new(folder, catalog);

    public async Task<IReadOnlyList<StationSummary>> ListAsync(CancellationToken ct)
    {
        List<StationSummary> summaries = [];
        Dictionary<string, StationClaims> claims = new(StringComparer.OrdinalIgnoreCase);

        // One text is held at a time, as in StationChecks.ClaimsAsync.
        foreach (string id in folder.Ids())
        {
            string? text = await folder.ReadAsync(id, ct);
            OnlineStation? running = online.ById(id);
            StationConfig? config = StationReader.Read(text);
            claims[id] = StationChecks.ClaimsOf(config);
            summaries.Add(new StationSummary(
                id,
                config?.Name,
                PlcLinkParser.AddressWritten(config?.Plc, catalog),
                config?.Transactions?.Count ?? 0,
                Overclocked(config),
                _checks.Problems(id, text),
                running?.Name,
                running is null || text is null ? null : ConfigurationDiff.Compare(running.Json, text, catalog).Count > 0,
                OnDisk: true,
                approvals.ViewOf(id, text)));
        }

        // A name another file claims is told once every file was read.
        summaries = [.. summaries.Select(summary => summary with { Errors = [.. summary.Errors, .. StationChecks.Clashes(summary.Id, summary.Name, claims)] })];

        // A running station whose file has since been deleted is still
        // running, and has to stay visible until somebody takes it offline.
        foreach (OnlineStation running in online.All.Where(station => !claims.ContainsKey(station.Id)))
        {
            StationConfig? config = StationReader.Read(running.Json);
            summaries.Add(new StationSummary(
                running.Id, running.Name, PlcLinkParser.AddressWritten(config?.Plc, catalog), config?.Transactions?.Count ?? 0, Overclocked(config), [], running.Name, Differs: null, OnDisk: false, Approval: null));
        }

        return summaries;
    }

    public async Task<StationDetail?> GetAsync(string id, CancellationToken ct)
    {
        if (await BothSidesAsync(id, ct) is not var (text, running))
        {
            if (!StationId.IsValid(id) || !folder.Holds(id))
            {
                return null;
            }

            (text, running) = (null, null);
        }

        Dictionary<string, StationClaims> claims = await _checks.ClaimsAsync(ct);
        StationClaims own = StationChecks.ClaimsOf(StationReader.Read(text));
        StationParseResult? parsed = text is null ? null : StationFile.Parse(text, catalog);
        return new StationDetail(
            id,
            text,
            text is null ? null : StationStamp.Of(text),
            [.. parsed?.Errors ?? _checks.UnreadableIf(id), .. StationChecks.Clashes(id, own.Name, claims)],
            [.. parsed?.Warnings ?? [], .. StationChecks.OtherSpellings(id, own.Credential, claims)],
            running?.Json,
            approvals.ViewOf(id, text));
    }

    public async Task<StationComparison?> CompareAsync(string id, CancellationToken ct)
    {
        if (await BothSidesAsync(id, ct) is not var (text, running))
        {
            return null;
        }

        // A side that does not exist is compared as one, so a station never
        // applied lists its whole file: everything applying it would change.
        return new StationComparison(ConfigurationDiff.Compare(running?.Json, text, catalog), text is null ? null : StationStamp.Of(text));
    }

    // Counted as written, an interval the engine refuses included: the tile
    // says what the file asks for, and its problems say what is wrong with it.
    private static int Overclocked(StationConfig? config)
    {
        return config?.Transactions?.Count(transaction => transaction?.Overclock is not null) ?? 0;
    }

    // The file and the running station for one id, offline and online; null
    // when neither exists.
    private async Task<(string? Text, OnlineStation? Running)?> BothSidesAsync(string id, CancellationToken ct)
    {
        string? text = StationId.IsValid(id) ? await folder.ReadAsync(id, ct) : null;
        OnlineStation? running = online.ById(id);
        return text is null && running is null ? null : (text, running);
    }
}
