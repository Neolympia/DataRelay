using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// What the editor answers with, for the page to show.

// One tile on the page. Endpoint, Transactions and Overclocked (those whose
// start condition is read by Overclock) come from the file, or from what runs
// when the file is gone; they are null and zero for a file that is not a
// station at all. Differs is null when there is nothing to compare: the
// station is not running, or its file is gone. Approval is null when the file
// can be applied without one.
public sealed record StationSummary(
    string Id,
    string? Name,
    string? Endpoint,
    int Transactions,
    int Overclocked,
    IReadOnlyList<ConfigurationError> Errors,
    string? Online,
    bool? Differs,
    bool OnDisk,
    DraftApproval? Approval);

// Warnings do not stop the station from being applied: a datum read and never
// used, one credential spelt two ways. Stamp is the offline text's, which a
// save made from it names.
public sealed record StationDetail(
    string Id,
    string? Offline,
    string? Stamp,
    IReadOnlyList<ConfigurationError> Errors,
    IReadOnlyList<ConfigurationError> Warnings,
    string? Online,
    DraftApproval? Approval);

// A saved file that needs a second person before it goes online: who saved it
// since the station was last applied, null when that is not known, whether
// a service's key saved it and a person has yet to, and the approval, null
// while it waits for one.
public sealed record DraftApproval(IReadOnlyList<string>? SavedBy, bool ByKey, Approval? Given);

// Stamp is the saved file's that was compared, null when there is none: an
// approval names it, so it is for what was looked at.
public sealed record StationComparison(IReadOnlyList<ConfigurationDifference> Differences, string? Stamp);

// One version in the list. Origin is null for one whose file will not open;
// Online is whether it is the one that runs.
public sealed record VersionSummary(int Number, VersionOrigin? Origin, bool Online);

public sealed record VersionDetail(int Number, VersionOrigin Origin, bool Online, string Text);

// Where a version differs from what runs and from the saved file; null for a
// side there is not, since the station does not run or its file is gone or
// will not open.
public sealed record VersionComparison(IReadOnlyList<VersionDifference>? Online, IReadOnlyList<VersionDifference>? Offline);

// Values are written as in ConfigurationDifference; Other is the side the
// version is compared with.
public sealed record VersionDifference(string Path, string? Version, string? Other);
