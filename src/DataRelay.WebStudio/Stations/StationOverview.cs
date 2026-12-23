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
        Dictionary<string, string?> texts = await _checks.ReadAllAsync(ct);
        Dictionary<string, StationConfig?> configs = texts.ToDictionary(pair => pair.Key, pair => StationReader.Read(pair.Value), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string?> names = configs.ToDictionary(pair => pair.Key, pair => pair.Value?.Name, StringComparer.OrdinalIgnoreCase);

        foreach ((string id, string? text) in texts)
        {
            OnlineStation? running = online.ById(id);
            StationConfig? config = configs[id];
            summaries.Add(new StationSummary(
                id,
                names[id],
                PlcLinkParser.AddressWritten(config?.Plc, catalog),
                config?.Transactions?.Count ?? 0,
                Overclocked(config),
                [.. _checks.Problems(id, text), .. StationChecks.Clashes(id, names[id], names)],
                running?.Name,
                running is null || text is null ? null : ConfigurationDiff.Compare(running.Json, text, catalog).Count > 0,
                OnDisk: true,
                approvals.ViewOf(id, text)));
        }

        // A running station whose file has since been deleted is still
        // running, and has to stay visible until somebody takes it offline.
        foreach (OnlineStation running in online.All.Where(station => !texts.ContainsKey(station.Id)))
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

        Dictionary<string, string?> texts = await _checks.ReadAllAsync(ct);
        StationParseResult? parsed = text is null ? null : StationFile.Parse(text, catalog);
        return new StationDetail(
            id,
            text,
            text is null ? null : StationStamp.Of(text),
            [.. parsed?.Errors ?? _checks.UnreadableIf(id), .. StationChecks.Clashes(id, StationReader.NameIn(text), StationChecks.NamesIn(texts))],
            [.. parsed?.Warnings ?? [], .. StationChecks.OtherSpellings(id, StationReader.Read(text)?.Database?.Credential, texts)],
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
