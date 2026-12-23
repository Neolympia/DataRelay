using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

public enum EditStatus
{
    Done,
    NotFound,

    // The request itself is wrong: a bad id, a body that is not a station.
    Rejected,

    // The file is fine to keep but not fit to run: errors are listed.
    Invalid,

    // It clashes with something else, another file or a running station.
    Conflict
}

// Errors travel with every outcome, a successful save included: a draft with
// problems is still worth keeping, and the page shows them beside the fields.
// Id is set when the change made a new file, whose name the page did not choose.
// Warnings say what did not stop the change but should be looked at.
public sealed record EditOutcome(EditStatus Status, IReadOnlyList<ConfigurationError> Errors, string? Id = null)
{
    public IReadOnlyList<ConfigurationError> Warnings { get; init; } = [];

    // The stamp of the file the change wrote, for the next save to name.
    public string? Stamp { get; init; }

    // The number of the version the change put to work, null for one that put none.
    public int? Version { get; init; }

    public static EditOutcome Done(IReadOnlyList<ConfigurationError>? errors = null) => new(EditStatus.Done, errors ?? []);

    public static EditOutcome Of(
        EditStatus status,
        string field,
        string code,
        string message,
        IReadOnlyDictionary<string, object>? values = null) =>
        new(status, [new ConfigurationError(field, code, message, values)]);
}
