using System.Globalization;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// What a change to a station answers when it is not made, worded once for the
// page, the terminal and an assistant alike.
internal static class EditRefusals
{
    public static EditOutcome? ForId(string id)
    {
        return StationId.IsValid(id)
            ? null
            : EditOutcome.Of(
                EditStatus.Rejected,
                "$",
                StationErrorCodes.IdInvalid,
                $"'{id}' cannot be a station file name: use letters, digits, '_', '-' and '.', at most {StationId.MaxLength} characters.",
                new Dictionary<string, object> { ["id"] = id, ["max"] = StationId.MaxLength });
    }

    // Changing what runs on the plant, or deleting a station's file, has to
    // say why: a year later, the reason in the log is all an auditor has to
    // go on.
    public static EditOutcome? Unexplained(string? reason)
    {
        return ChangeReason.Given(reason) is not { } given || ChangeReason.IsTooLong(given)
            ? EditOutcome.Of(
                EditStatus.Rejected,
                "Reason",
                StationErrorCodes.ReasonRequired,
                string.Create(CultureInfo.InvariantCulture, $"Say why, in at most {ChangeReason.MaxLength:N0} characters: the audit log keeps the reason with the change."),
                new Dictionary<string, object> { ["max"] = ChangeReason.MaxLength })
            : null;
    }

    public static EditOutcome CannotSeal { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.CannotSeal,
        "The data key cannot be opened here, or this computer has none: nothing can be saved.");

    // bytes is how long the station's text is, as sent or as it would be
    // saved, told rounded up so that it never reads as the limit itself.
    public static EditOutcome? ForSize(int bytes)
    {
        const int Megabyte = 1024 * 1024;
        const int Most = StationEditor.MaxStationBytes / Megabyte;
        double size = Math.Ceiling(bytes * 10.0 / Megabyte) / 10;
        return bytes <= StationEditor.MaxStationBytes
            ? null
            : EditOutcome.Of(
                EditStatus.Rejected,
                "$",
                StationErrorCodes.TooLarge,
                string.Create(CultureInfo.InvariantCulture, $"The station's file would be {size} MB, and at most {Most} MB is saved: divide its transactions between two stations, or read and write arrays in place of long lists of tags."),
                new Dictionary<string, object> { ["size"] = size, ["max"] = Most });
    }

    public static EditOutcome TooManySaved { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.TooManySaved,
        $"{StationSet.MaxStations} stations are saved, as many as DataRelay runs: delete one that is no longer needed, then save this one.",
        new Dictionary<string, object> { ["max"] = StationSet.MaxStations });

    // The file is there and will not open.
    public static EditOutcome Unreadable(string id) =>
        new(EditStatus.Invalid, [StationFile.Unreadable(StationId.FileName(id))]);

    public static EditOutcome NoFile(string id) => EditOutcome.Of(
        EditStatus.NotFound,
        "$",
        StationErrorCodes.NoFile,
        $"There is no {StationId.FileName(id)}.",
        new Dictionary<string, object> { ["file"] = StationId.FileName(id) });

    // A version that is not there, or whose file will not open.
    public static EditOutcome ForVersion(string id, int number, SealedState state) => state == SealedState.Absent
        ? EditOutcome.Of(
            EditStatus.NotFound,
            "$",
            StationErrorCodes.NoVersion,
            string.Create(CultureInfo.InvariantCulture, $"Station '{id}' has no version {number}."),
            new Dictionary<string, object> { ["id"] = id, ["number"] = number.ToString(CultureInfo.InvariantCulture) })
        : new EditOutcome(EditStatus.Invalid, [StationFile.Unreadable(VersionFolder.FileName(id, number))]);

    // What the file holds now is somebody else's work, which the save would
    // undo without either of them knowing.
    public static EditOutcome ChangedMeanwhile { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.ChangedMeanwhile,
        "The station has changed since it was opened: somebody else saved it, or another window did. Note down your change, go back and open the station again.");

    public static EditOutcome NotApproved { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.NotApproved,
        "Four eyes are on: the saved file can be applied once somebody who did not save it has approved it. Going back to a version needs no approval.");

    // Approving and applying name the text that was looked at.
    public static EditOutcome? Unstamped(string? stamp) => string.IsNullOrWhiteSpace(stamp)
        ? EditOutcome.Of(
            EditStatus.Rejected,
            "Stamp",
            StationErrorCodes.StampRequired,
            "Say which saved file you mean: compare it with what runs, and give the stamp the comparison answers.")
        : null;

    // What was looked at is not what would be approved or applied.
    public static EditOutcome ComparedMeanwhile { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.ComparedMeanwhile,
        "The station has been saved again since you compared it: compare it again before going on.");

    public static EditOutcome ApprovedByAPerson { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.ApprovedByAPerson,
        "Only a person signed in with their own account can approve a station, never a key.");

    public static EditOutcome NothingToApprove { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.NothingToApprove,
        "There is nothing to approve: the saved file is approved already, or it is what was last applied.");

    public static EditOutcome SavedByUnknown { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.SavedByUnknown,
        "Who saved this file is not known, so nobody can approve it: save the station again, then somebody else can.");

    public static EditOutcome SavedByKey { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.SavedByKey,
        "This file was saved with an API key, so no person answers for it yet: a person has to save the station again, then somebody else can approve it.");

    public static EditOutcome OwnChange { get; } = EditOutcome.Of(
        EditStatus.Conflict,
        "$",
        StationErrorCodes.OwnChange,
        "You have saved this station since it was last applied: somebody else has to approve it.");

    public static EditOutcome NameTaken(string name, string takenBy) => EditOutcome.Of(
        EditStatus.Conflict,
        "Name",
        StationErrorCodes.NameTaken,
        $"Station name '{name}' is already used by {StationId.FileName(takenBy)}.",
        new Dictionary<string, object> { ["name"] = name, ["file"] = StationId.FileName(takenBy) });

    public static EditOutcome NameRunning(string name, string runningFrom) => EditOutcome.Of(
        EditStatus.Conflict,
        "Name",
        StationErrorCodes.NameRunning,
        $"Station '{name}' is already running from {StationId.FileName(runningFrom)}.",
        new Dictionary<string, object> { ["name"] = name, ["file"] = StationId.FileName(runningFrom) });

    public static EditOutcome NotRunning(string name) => EditOutcome.Of(
        EditStatus.NotFound,
        "$",
        StationErrorCodes.NotRunning,
        $"Station '{name}' is not running.",
        new Dictionary<string, object> { ["name"] = name });
}
