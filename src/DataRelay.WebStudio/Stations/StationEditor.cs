using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// Every change to a plant's configuration goes through here, the way a PLC's
// engineering tool works: saving writes the file and nothing else (offline),
// applying hands a sound file to the engine (online) and keeps it as what the
// next start runs, and StationOverview compares the two before anyone applies
// anything. Keeping it in one place is also what lets the audit log hear about
// every change from a single spot: each is recorded before it is made, with
// what it changes, and not made if it cannot be.
public sealed class StationEditor(
    StationFolder folder,
    OnlineFolder kept,
    OnlineStations online,
    StationSupervisor supervisor,
    ISecretResolver secrets,
    SignatureCheck signatures,
    AuditLog audit,
    PieceCatalog catalog,
    LogAliases aliases) : IDisposable
{
    private const string UnreadableContent = "The file would not open, so what it held is not known.";
    private const string NoLongerKept = "The station was kept to run at the next start without running now, and no longer is.";

    // One change at a time, so a file and the running station it belongs to
    // never move apart halfway through two requests.
    private readonly SemaphoreSlim _changes = new(1, 1);

    private readonly StationChecks _checks = new(folder, catalog);

    public void Dispose() => _changes.Dispose();

    // A change to a station's file or to what runs is refused for an id no
    // file can have, or without a reason for the log.
    private static EditOutcome? Unfounded(string id, string? reason) => EditRefusals.ForId(id) ?? EditRefusals.Unexplained(reason);

    private async Task<EditOutcome> OneAtATimeAsync(Func<Task<EditOutcome>> change, CancellationToken ct)
    {
        await _changes.WaitAsync(ct);
        try
        {
            return await change();
        }
        finally
        {
            _changes.Release();
        }
    }

    // The file name is derived here rather than chosen by the page, so a new
    // station can never land on an existing one.
    public async Task<EditOutcome> CreateAsync(
        string? name, string? endpoint, string? controller, IReadOnlyDictionary<string, string?>? fields, AuditActor by, CancellationToken ct)
    {
        if (CannotSeal() is { } refused)
        {
            return refused;
        }

        string trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return EditOutcome.Of(EditStatus.Rejected, "Name", StationErrorCodes.NameRequired, "A station needs a name.");
        }

        if (StationDraft.Refused(controller, fields, catalog) is { } wrong)
        {
            return wrong;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                Dictionary<string, string?> names = await _checks.NamesAsync(ct);
                if (names.FirstOrDefault(pair => string.Equals(pair.Value, trimmed, StringComparison.OrdinalIgnoreCase)) is { Key: { } taken })
                {
                    return EditRefusals.NameTaken(trimmed, taken);
                }

                string id = StationId.From(trimmed, folder.Ids());
                string text = StationConfigJson.Serialize(StationDraft.New(trimmed, controller, endpoint, fields, catalog));

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationSaved, by, id, Changes: Differences(null, text)),
                    () => folder.WriteAsync(id, text, CancellationToken.None),
                    ct);
                return EditOutcome.Done(_checks.Problems(text)) with { Id = id, Version = StationVersion.Of(text) };
            },
            ct);
    }

    // The body is kept even when it would not run: a half-finished station
    // is still worth saving, and its problems come back with the outcome. Only
    // something that is not a station at all is refused.
    // Version is the one of the file the body was made from: a file that has
    // changed since, or is gone, is left as it is and the save refused. Null
    // is for whoever means to replace whatever is there, as an import does.
    public async Task<EditOutcome> SaveAsync(string id, JsonElement body, string? version, AuditActor by, CancellationToken ct)
    {
        if ((EditRefusals.ForId(id) ?? CannotSeal()) is { } refused)
        {
            return refused;
        }

        StationConfig? config;
        try
        {
            config = body.Deserialize<StationConfig>(StationConfigJson.Options);
        }
        catch (JsonException ex)
        {
            return EditOutcome.Of(
                EditStatus.Rejected,
                ex.Path ?? "$",
                StationErrorCodes.NotAStationDetail,
                $"Not a station: {ex.Message}",
                new Dictionary<string, object> { ["detail"] = ex.Message });
        }

        if (config is null)
        {
            return EditOutcome.Of(EditStatus.Rejected, "$", StationErrorCodes.NotAStation, "Not a station.");
        }

        // The page and an assistant send the address as a person typed it: its
        // protocol completes it here, so the saved file holds it whole whoever
        // sent it.
        if (config.Plc is not null)
        {
            config = config with { Plc = PlcLinkParser.Completed(config.Plc, catalog) };
        }

        string text = StationConfigJson.Serialize(config);

        return await OneAtATimeAsync(
            async () =>
            {
                string? before = await folder.ReadAsync(id, ct);

                // What cannot be read cannot be shown as changed in the log, and
                // may yet open again: it has to be deleted first, on purpose.
                if (before is null && folder.Holds(id))
                {
                    return EditRefusals.Unreadable(id);
                }

                if (version is not null && (before is null || StationVersion.Of(before) != version))
                {
                    return EditRefusals.ChangedMeanwhile;
                }

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationSaved, by, id, Changes: Differences(before, text)),
                    () => folder.WriteAsync(id, text, CancellationToken.None),
                    ct);

                Dictionary<string, string?> names = await _checks.NamesAsync(ct);
                return EditOutcome.Done([.. _checks.Problems(text), .. StationChecks.Clashes(id, config.Name, names)]) with { Version = StationVersion.Of(text) };
            },
            ct);
    }

    // Only the file goes. A station running from it keeps running until it
    // is taken offline, as a deleted block stays in a PLC until the next
    // download.
    // What the file held goes into the log with it, since nothing else
    // will remember, and so does a reason, as for a change to what runs:
    // the file is gone for good. A station that was applied but could not
    // start is not running, so nobody could take it offline: it goes with its
    // file, or alone when that is already gone, rather than come back at a
    // later start.
    public async Task<EditOutcome> DeleteAsync(string id, AuditActor by, string? reason, CancellationToken ct)
    {
        if (Unfounded(id, reason) is { } refused)
        {
            return refused;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                bool keptIdle = online.ById(id) is null && kept.Holds(id);
                if (!folder.Holds(id) && !keptIdle)
                {
                    return EditRefusals.NoFile(id);
                }

                // A file that will not open can still go: nothing else clears it.
                // The log says so, having nothing of what it held to keep.
                string? before = folder.Holds(id) ? await folder.ReadAsync(id, ct) : kept.Read(id);
                string note = string.Join(' ', new[] { before is null ? UnreadableContent : null, keptIdle ? NoLongerKept : null }.OfType<string>());
                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationDeleted, by, id, ChangeReason.Given(reason), Differences(before, null), note.Length == 0 ? null : note),
                    () =>
                    {
                        if (keptIdle)
                        {
                            kept.Delete(id);
                        }

                        return Task.FromResult(folder.Delete(id));
                    },
                    ct);
                return EditOutcome.Done();
            },
            ct);
    }

    public async Task<EditOutcome> ApplyAsync(string id, AuditActor by, string? reason, CancellationToken ct)
    {
        if (Unfounded(id, reason) is { } refused)
        {
            return refused;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                ApplyCheck check = await CheckApplyAsync(id, ct);
                if (check is not ApplyCheck.Ready ready)
                {
                    return ((ApplyCheck.Refused)check).Outcome;
                }

                // Once recorded, the change is made whatever happens to the
                // request: a station half-replaced because a browser went away is
                // worse than one replaced a moment after nobody was watching.
                Station station = ready.Station;
                OnlineStation? previous = online.ById(id);
                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationApplied, by, id, ChangeReason.Given(reason), Differences(previous?.Json, ready.Text), ready.Detail),
                    async () =>
                    {
                        // Before the engine hears of it: a disk that refuses
                        // the file leaves what runs as it was, rather than
                        // something the next start would not run.
                        kept.Keep(id, station.Name, ready.Text);
                        if (previous is not null && !previous.Name.Equals(station.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            await supervisor.RemoveAsync(previous.Name, CancellationToken.None);
                            online.Remove(previous.Name);
                        }

                        // Known before the station runs, so its first failure to
                        // connect already logs no name of it or of its database.
                        aliases.Know(PlantNames.In(station, secrets, catalog));
                        await supervisor.ApplyAsync(station, CancellationToken.None);
                        online.Set(new OnlineStation(station.Name, id, ready.Text));
                    },
                    ct);
                return EditOutcome.Done() with { Warnings = ready.Warnings };
            },
            ct);
    }

    public async Task<EditOutcome> TakeOfflineAsync(string name, AuditActor by, string? reason, CancellationToken ct)
    {
        if (EditRefusals.Unexplained(reason) is { } refused)
        {
            return refused;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                if (online.ByName(name) is not { } running)
                {
                    return EditRefusals.NotRunning(name);
                }

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationTakenOffline, by, running.Id, ChangeReason.Given(reason), Detail: running.Name),
                    async () =>
                    {
                        // Stopped first, whatever the disk then answers. A
                        // file that will not go leaves the station listed as
                        // online, so whoever stopped it can ask again before
                        // a start runs it.
                        await supervisor.RemoveAsync(running.Name, CancellationToken.None);
                        kept.Delete(running.Id);
                        online.Remove(running.Name);
                    },
                    ct);
                return EditOutcome.Done();
            },
            ct);
    }

    // Whether the file can go online now: it opens and is valid, its name is
    // free among the files and the running stations, its credential is there
    // and its procedures match what the database says of them. Called with
    // the changes held, so nothing moves between the check and the change.
    private async Task<ApplyCheck> CheckApplyAsync(string id, CancellationToken ct)
    {
        string? text = await folder.ReadAsync(id, ct);
        if (text is null)
        {
            return new ApplyCheck.Refused(folder.Holds(id) ? EditRefusals.Unreadable(id) : EditRefusals.NoFile(id));
        }

        StationParseResult parsed = StationFile.Parse(text, catalog);
        List<ConfigurationError> errors = [.. parsed.Errors, .. StationChecks.Clashes(id, StationReader.NameIn(text), await _checks.NamesAsync(ct))];
        if (errors.Count > 0 || !parsed.Succeeded)
        {
            return new ApplyCheck.Refused(new EditOutcome(EditStatus.Invalid, errors));
        }

        Station station = parsed.Station;
        if (online.ByName(station.Name) is { } other && !other.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        {
            return new ApplyCheck.Refused(EditRefusals.NameRunning(station.Name, other.Id));
        }

        // One more than a start takes would leave every station out of it.
        if (!kept.Holds(id) && kept.Count >= StationSet.MaxStations)
        {
            return new ApplyCheck.Refused(new EditOutcome(EditStatus.Conflict, [StationSet.TooMany(kept.Count)]));
        }

        if (!DatabaseCredential.TryConnectionOf(station.Database, secrets, catalog, out Secret? connection, out ConfigurationError? problem))
        {
            return new ApplyCheck.Refused(new EditOutcome(EditStatus.Invalid, [problem]));
        }

        SignatureCheckResult checkedOut = await signatures.CheckAsync(station, connection, ct);
        if (checkedOut.Errors.Count > 0)
        {
            return new ApplyCheck.Refused(new EditOutcome(EditStatus.Invalid, checkedOut.Errors) { Warnings = checkedOut.Warnings });
        }

        // The log keeps which procedures went online unchecked, so a
        // failing run later can be traced to a check that never happened.
        string provider = station.Database.Provider.Title;
        string detail = checkedOut.Unchecked.Count == 0
            ? station.Name
            : checkedOut.Offered
                ? $"{station.Name}; not checked against {provider}, which did not answer: {string.Join(", ", checkedOut.Unchecked)}"
                : $"{station.Name}; not checked, {provider} offers no signatures: {string.Join(", ", checkedOut.Unchecked)}";
        return new ApplyCheck.Ready(station, text, detail, checkedOut.Warnings);
    }

    private EditOutcome? CannotSeal() => folder.CanSave ? null : EditRefusals.CannotSeal;

    private IReadOnlyList<AuditChange> Differences(string? before, string? after)
    {
        return [.. ConfigurationDiff.Compare(before, after, catalog)
            .Select(difference => new AuditChange(difference.Path, difference.Online, difference.Offline))];
    }

    // What the check before applying decides: the outcome that refuses, or
    // the station ready with its text, the detail for the log and the
    // warnings that did not stop it.
    private abstract record ApplyCheck
    {
        private ApplyCheck()
        {
        }

        public sealed record Refused(EditOutcome Outcome) : ApplyCheck;

        public sealed record Ready(Station Station, string Text, string Detail, IReadOnlyList<ConfigurationError> Warnings) : ApplyCheck;
    }
}
