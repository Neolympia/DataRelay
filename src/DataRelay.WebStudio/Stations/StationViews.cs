using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// What the editor answers with, for the page to show.

// One tile on the page. Endpoint, Transactions and Overclocked (those whose
// start condition is read by Overclock) come from the file, or from what runs
// when the file is gone; they are null and zero for a file that is not a
// station at all. Differs is null when there is nothing to compare: the
// station is not running, or its file is gone.
public sealed record StationSummary(
    string Id,
    string? Name,
    string? Endpoint,
    int Transactions,
    int Overclocked,
    IReadOnlyList<ConfigurationError> Errors,
    string? Online,
    bool? Differs,
    bool OnDisk);

// Warnings do not stop the station from being applied: a datum read and never
// used, one credential spelt two ways. Version is the offline text's, which a
// save made from it names.
public sealed record StationDetail(
    string Id,
    string? Offline,
    string? Version,
    IReadOnlyList<ConfigurationError> Errors,
    IReadOnlyList<ConfigurationError> Warnings,
    string? Online);

public sealed record StationComparison(IReadOnlyList<ConfigurationDifference> Differences);
