using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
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
// approving lets a saved file go online where that takes two people, applying
// hands a sound file to the engine (online), keeps it as what the next start
// runs and as a new version of the station, and StationOverview compares the
// two before anyone applies anything. Keeping it in one place is also what
// lets the audit log hear about every change from a single spot: each is
// recorded before it is made, with what it changes, and not made if it cannot
// be.
public sealed class StationEditor(
    StationFolder folder,
    OnlineFolder kept,
    VersionFolder versions,
    OnlineStations online,
    FourEyesSwitch fourEyes,
    DraftApprovals approvals,
    StationSupervisor supervisor,
    ISecretResolver secrets,
    SignatureCheck signatures,
    AuditLog audit,
    PieceCatalog catalog,
    LogAliases aliases) : IDisposable
{
    // The most a station's saved text may take. Every look at the stations
    // reads all the saved ones, so without a ceiling on each and on how many
    // there are (StationSet.MaxStations) one account that may edit could
    // leave DataRelay without memory, and the plant stopped, start after
    // start. It bounds what is saved, never what is read: a file already
    // larger still runs, and has to be made smaller only to be saved again.
    public const int MaxStationBytes = 2 * 1024 * 1024;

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

                if (HoldsAsManyAsRun())
                {
                    return EditRefusals.TooManySaved;
                }

                string id = StationId.From(trimmed, folder.Ids());
                string text = StationConfigJson.Serialize(StationDraft.New(trimmed, controller, endpoint, fields, catalog));
                if (EditRefusals.ForSize(Encoding.UTF8.GetByteCount(text)) is { } tooLarge)
                {
                    return tooLarge;
                }

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationSaved, by, id, Changes: Differences(null, text)),
                    () => approvals.SavingAsync(id, null, text, by, () => folder.WriteAsync(id, text, CancellationToken.None)),
                    ct);
                return EditOutcome.Done(_checks.Problems(text)) with { Id = id, Stamp = StationStamp.Of(text) };
            },
            ct);
    }

    // The body is kept even when it would not run: a half-finished station
    // is still worth saving, and its problems come back with the outcome. Only
    // something that is not a station at all is refused.
    // Stamp is the one of the file the body was made from: a file that has
    // changed since, or is gone, is left as it is and the save refused. Null
    // is for whoever means to replace whatever is there, as an import does.
    public async Task<EditOutcome> SaveAsync(string id, JsonElement body, string? stamp, AuditActor by, CancellationToken ct)
    {
        // The body is measured before it becomes objects, which take many times
        // its size, and again as it would be saved, indented.
        if ((EditRefusals.ForId(id) ?? CannotSeal() ?? EditRefusals.ForSize(JsonMarshal.GetRawUtf8Value(body).Length)) is { } refused)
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
        if (EditRefusals.ForSize(Encoding.UTF8.GetByteCount(text)) is { } tooLarge)
        {
            return tooLarge;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                // Two ids that differ only in case are one station: on a disk
                // that tells them apart a second file would name it twice, and
                // the list of stations could not be read.
                id = folder.Ids().FirstOrDefault(kept => kept.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? id;
                string? before = await folder.ReadAsync(id, ct);

                // What cannot be read cannot be shown as changed in the log, and
                // may yet open again: it has to be deleted first, on purpose.
                if (before is null && folder.Holds(id))
                {
                    return EditRefusals.Unreadable(id);
                }

                if (stamp is not null && (before is null || StationStamp.Of(before) != stamp))
                {
                    return EditRefusals.ChangedMeanwhile;
                }

                if (before is null && HoldsAsManyAsRun())
                {
                    return EditRefusals.TooManySaved;
                }

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationSaved, by, id, Changes: Differences(before, text)),
                    () => approvals.SavingAsync(id, before, text, by, () => folder.WriteAsync(id, text, CancellationToken.None)),
                    ct);

                Dictionary<string, string?> names = await _checks.NamesAsync(ct);
                return EditOutcome.Done([.. _checks.Problems(text), .. StationChecks.Clashes(id, config.Name, names)]) with { Stamp = StationStamp.Of(text) };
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

                        folder.Delete(id);
                        approvals.Forget(id);
                        return Task.CompletedTask;
                    },
                    ct);
                return EditOutcome.Done();
            },
            ct);
    }

    // Lets the saved file with this stamp go online; applying it stays an act
    // of its own, whose moment is for whoever is at the line to choose. The
    // stamp says which text was looked at, and the log keeps what it would
    // have changed then.
    public async Task<EditOutcome> ApproveAsync(string id, string? stamp, AuditActor by, CancellationToken ct)
    {
        if ((EditRefusals.ForId(id) ?? EditRefusals.Unstamped(stamp)) is { } refused)
        {
            return refused;
        }

        return await OneAtATimeAsync(
            async () =>
            {
                if (await folder.ReadAsync(id, ct) is not { } text)
                {
                    return NotReadable(id);
                }

                if (StationStamp.Of(text) != stamp)
                {
                    return EditRefusals.ComparedMeanwhile;
                }

                DraftApprovals.Standing standing = approvals.Of(id, text);
                if (DraftApprovals.RefusedTo(by, standing) is { } notTheirs)
                {
                    return notTheirs;
                }

                await audit.RecordAsync(
                    new AuditRecord(AuditAction.StationApproved, by, id, Changes: Differences(online.ById(id)?.Json, text), Detail: StationReader.NameIn(text)),
                    entry =>
                    {
                        approvals.Approve(id, text, standing, new Approval(by.Name!, entry.Time));
                        return Task.CompletedTask;
                    },
                    ct);
                return EditOutcome.Done() with { Stamp = stamp };
            },
            ct);
    }

    // Turned with the changes held, so no station goes online without an
    // approval after the entry that says four eyes are on. Asking for what is
    // already so records nothing.
    public Task SetFourEyesAsync(bool on, AuditActor by, CancellationToken ct) => OneAtATimeAsync(
        async () =>
        {
            if (fourEyes.On != on)
            {
                await audit.RecordAsync(
                    new AuditRecord(on ? AuditAction.FourEyesOn : AuditAction.FourEyesOff, by),
                    () =>
                    {
                        fourEyes.Set(on);
                        return Task.CompletedTask;
                    },
                    ct);
            }

            return EditOutcome.Done();
        },
        ct);

    // The stamp says which text was looked at, as for an approval: a file
    // saved again since would go online under the name of somebody who never
    // saw it.
    public async Task<EditOutcome> ApplyAsync(string id, string? stamp, AuditActor by, string? reason, CancellationToken ct) =>
        Unfounded(id, reason) ?? EditRefusals.Unstamped(stamp)
        ?? await PutOnlineAsync(id, null, () => CheckSavedAsync(id, stamp, ct), by, reason, ct);

    // Going back to a version is applying it, with the checks of any other
    // text, and makes a new version. The saved file is left as it is: it may
    // hold somebody's work half done. It takes one person even with four eyes
    // on: the text ran before, and a line that stands still at night must not
    // wait for a second one.
    public async Task<EditOutcome> ApplyVersionAsync(string id, int number, AuditActor by, string? reason, CancellationToken ct) =>
        Unfounded(id, reason)
        ?? await PutOnlineAsync(id, number, () => CheckVersionAsync(id, number, ct), by, reason, ct);

    // from is the version to go back to, null for the saved file. The check is
    // made with the changes held, so nothing moves between it and the change.
    private Task<EditOutcome> PutOnlineAsync(string id, int? from, Func<Task<ApplyCheck>> checking, AuditActor by, string? reason, CancellationToken ct) =>
        OneAtATimeAsync(
            async () =>
            {
                ApplyCheck check = await checking();
                if (check is not ApplyCheck.Ready ready)
                {
                    return ((ApplyCheck.Refused)check).Outcome;
                }

                // Once recorded, the change is made whatever happens to the
                // request: a station half-replaced because a browser went away is
                // worse than one replaced a moment after nobody was watching.
                Station station = ready.Station;
                OnlineStation? previous = online.ById(id);
                int number = versions.NextOf(id);
                string because = ChangeReason.Given(reason)!;
                await audit.RecordAsync(
                    new AuditRecord(
                        from is null ? AuditAction.StationApplied : AuditAction.StationVersionApplied,
                        by,
                        id,
                        because,
                        Differences(previous?.Json, ready.Text),
                        Detail(station.Name, number, from, ready.ApprovedBy, ready.Unchecked)),
                    async entry =>
                    {
                        // Both before the engine hears of it: a disk that
                        // refuses either file leaves what runs as it was,
                        // rather than something the next start would not run,
                        // or that nobody could come back to.
                        versions.Write(id, number, new StationVersion(new VersionOrigin(entry.Time, by.Name, because, from, ready.ApprovedBy), ready.Text));
                        try
                        {
                            kept.Keep(id, station.Name, ready.Text);
                        }
                        catch
                        {
                            versions.Withdraw(id, number);
                            throw;
                        }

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
                return EditOutcome.Done() with { Warnings = ready.Warnings, Version = number };
            },
            ct);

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

    // The names in it are quoted: a station called "Linea1; approved by Olga"
    // would otherwise say an approval nobody gave.
    private static string Detail(string name, int number, int? from, string? approvedBy, string? notChecked)
    {
        string version = from is null
            ? string.Create(CultureInfo.InvariantCulture, $"{GivenName.Quoted(name)}; version {number}")
            : string.Create(CultureInfo.InvariantCulture, $"{GivenName.Quoted(name)}; version {number}, from version {from}");
        return string.Join("; ", new[] { version, approvedBy is null ? null : $"approved by {approvedBy}", notChecked }.OfType<string>());
    }

    private EditOutcome NotReadable(string id) => folder.Holds(id) ? EditRefusals.Unreadable(id) : EditRefusals.NoFile(id);

    // Whether the version named can go online now.
    private async Task<ApplyCheck> CheckVersionAsync(string id, int number, CancellationToken ct)
    {
        (SealedState state, StationVersion? version) = versions.Open(id, number);
        return version is null ? new ApplyCheck.Refused(EditRefusals.ForVersion(id, number, state)) : await CheckTextAsync(id, version.Text, ct);
    }

    // Whether the saved file can go online now, being the one with this stamp.
    private async Task<ApplyCheck> CheckSavedAsync(string id, string? stamp, CancellationToken ct)
    {
        if (await folder.ReadAsync(id, ct) is not { } text)
        {
            return new ApplyCheck.Refused(NotReadable(id));
        }

        if (StationStamp.Of(text) != stamp)
        {
            return new ApplyCheck.Refused(EditRefusals.ComparedMeanwhile);
        }

        // The text's own problems come first: mending one makes another text,
        // which would need its approval again.
        ApplyCheck check = await CheckTextAsync(id, text, ct);
        if (check is not ApplyCheck.Ready ready)
        {
            return check;
        }

        DraftApprovals.Standing standing = approvals.Of(id, text);
        return approvals.Withheld(standing) is { } withheld ? new ApplyCheck.Refused(withheld) : ready with { ApprovedBy = standing.Approval?.By };
    }

    // The text is valid, its name is free among the files and the running
    // stations, its credential is there and its procedures match what the
    // database says of them.
    private async Task<ApplyCheck> CheckTextAsync(string id, string text, CancellationToken ct)
    {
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
        string? notChecked = checkedOut.Unchecked.Count == 0
            ? null
            : checkedOut.Offered
                ? $"not checked against {provider}, which did not answer: {string.Join(", ", checkedOut.Unchecked.Select(GivenName.Quoted))}"
                : $"not checked, {provider} offers no signatures: {string.Join(", ", checkedOut.Unchecked.Select(GivenName.Quoted))}";
        return new ApplyCheck.Ready(station, text, notChecked, checkedOut.Warnings);
    }

    private bool HoldsAsManyAsRun() => folder.Ids().Count >= StationSet.MaxStations;

    private EditOutcome? CannotSeal() => folder.CanSave ? null : EditRefusals.CannotSeal;

    private IReadOnlyList<AuditChange> Differences(string? before, string? after)
    {
        return [.. ConfigurationDiff.Compare(before, after, catalog)
            .Select(difference => new AuditChange(difference.Path, difference.Online, difference.Offline))];
    }

    // What the check before applying decides: the outcome that refuses, or
    // the station ready with its text, what the log says of procedures that
    // went unchecked (null for none), the warnings that did not stop it and
    // who approved the text, null for nobody.
    private abstract record ApplyCheck
    {
        private ApplyCheck()
        {
        }

        public sealed record Refused(EditOutcome Outcome) : ApplyCheck;

        public sealed record Ready(Station Station, string Text, string? Unchecked, IReadOnlyList<ConfigurationError> Warnings, string? ApprovedBy = null) : ApplyCheck;
    }
}
