using System.ComponentModel;
using System.Text.Json;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The changes to the line, as the editor makes them: a station saved
// (offline), then applied to run (online) or taken off. Each tells its
// client whether it overwrites or removes something (Destructive) and
// whether asking twice does more than asking once (Idempotent), so the
// client can ask a person first; those that reach a PLC say so (OpenWorld).
// Who asked goes into the audit log as through MCP, with the key's id.
[McpServerToolType]
public static class LineTools
{
    private const string StationId = "The station's id, as list_stations gives it.";
    private const string Reason = "Why, in at most 1000 characters: the audit log keeps it with the change, and the change is refused without it.";

    [McpServerTool(Name = "create_station", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("A new station's saved (offline) file, holding only its name, the kind of controller and its PLC's address, with the rest of its protocol's section as the protocol advises; the credential, the timeouts and the transactions are then filled with save_station, and show as the file's errors until they are. The answer gives the new station's id and its file's stamp.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("POST", "/api/stations")]
    public static Task<CallToolResult> CreateStation(
        IHttpContextAccessor http,
        StationEditor editor,
        [Description("The station's name.")] string? name = null,
        [Description("The PLC's address, as typed: the protocol that reaches the controller completes it, as read_catalog describes its address field.")] string? endpoint = null,
        [Description("The kind of PLC, as read_catalog names it.")] string? controller = null,
        [Description("Fields of the protocol's section chosen in place of what the protocol advises, by their keys, as read_catalog lists them with their choices.")]
        IReadOnlyDictionary<string, string?>? fields = null,
        CancellationToken ct = default) =>
        EditAsync(editor, each => each.CreateAsync(name, endpoint, controller, fields, ToolRequest.Actor(http), ct));

    [McpServerTool(Name = "save_station", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Replaces a station's saved (offline) file with the one given, or creates it, kept even when incomplete; the answer lists its errors and warnings, and the stamp the file now has. What runs (online) changes only with apply_station.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("PUT", "/api/stations/{id}")]
    public static Task<CallToolResult> SaveStation(
        [Description(StationId)] string id,
        [Description("The whole station as JSON, in the shape read_station gives its saved file; read_transaction_schema says what a transaction may hold.")] JsonElement station,
        [Description("The stamp read_station gave with the saved file this one was made from, or the last save or create_station answered: refused if somebody has changed the file since, so read it again and make the change on what it holds now. Null replaces whatever is there: only for a new file, or when a person asked for that.")] string? stamp,
        IHttpContextAccessor http,
        StationEditor editor,
        CancellationToken ct) =>
        EditAsync(editor, each => each.SaveAsync(id, station, stamp, ToolRequest.Actor(http), ct));

    [McpServerTool(Name = "delete_station", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Deletes a station's saved (offline) file for good; the audit log keeps what it held. A station running (online) from it keeps running until take_station_offline stops it.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("POST", "/api/stations/{id}/delete")]
    public static Task<CallToolResult> DeleteStation(
        [Description(StationId)] string id,
        IHttpContextAccessor http,
        StationEditor editor,
        [Description(Reason)] string? reason = null,
        CancellationToken ct = default) =>
        EditAsync(editor, each => each.DeleteAsync(id, ToolRequest.Actor(http), reason, ct));

    [McpServerTool(Name = "apply_station", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Makes a station's saved (offline) file the one that runs (online) on the plant, in place of what ran; refused, with the errors, while the saved file cannot run, or, with four eyes on (read_four_eyes), while no second person has approved it. compare_station says first what it would change, and gives the stamp to apply it with.")]
    [Authorize(Policy = nameof(Capability.ApplyConfiguration))]
    [Mirrors("POST", "/api/stations/{id}/apply")]
    public static Task<CallToolResult> ApplyStation(
        [Description(StationId)] string id,
        IHttpContextAccessor http,
        StationEditor editor,
        [Description("The stamp compare_station gave with the saved file it compared; the change is refused without it, or if somebody has saved the file since: compare it again then, and look at what it would change now.")] string? stamp = null,
        [Description(Reason)] string? reason = null,
        CancellationToken ct = default) =>
        EditAsync(editor, each => each.ApplyAsync(id, stamp, ToolRequest.Actor(http), reason, ct));

    [McpServerTool(Name = "apply_station_version", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Goes back to a version of a station: makes its text the one that runs (online) on the plant, in place of what runs, with the checks of apply_station and as a new version. The saved (offline) file stays as it is. compare_station_version says first what it would change.")]
    [Authorize(Policy = nameof(Capability.ApplyConfiguration))]
    [Mirrors("POST", "/api/stations/{id}/versions/{number}/apply")]
    public static Task<CallToolResult> ApplyStationVersion(
        [Description(StationId)] string id,
        [Description("The version's number, as list_station_versions gives it.")] int number,
        IHttpContextAccessor http,
        StationEditor editor,
        [Description(Reason)] string? reason = null,
        CancellationToken ct = default) =>
        EditAsync(editor, each => each.ApplyVersionAsync(id, number, ToolRequest.Actor(http), reason, ct));

    [McpServerTool(Name = "take_station_offline", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Stops a running (online) station: its transactions no longer run on the plant. Its saved (offline) file stays.")]
    [Authorize(Policy = nameof(Capability.ApplyConfiguration))]
    [Mirrors("POST", "/api/online/{name}/take-offline")]
    public static Task<CallToolResult> TakeStationOffline(
        [Description("The running station's name, as list_stations or read_state gives it.")] string name,
        IHttpContextAccessor http,
        StationEditor editor,
        [Description(Reason)] string? reason = null,
        CancellationToken ct = default) =>
        EditAsync(editor, each => each.TakeOfflineAsync(name, ToolRequest.Actor(http), reason, ct));

    [McpServerTool(Name = "retry_station", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Makes a running (online) station that is waiting to reach its PLC try again now, rather than at the end of its wait, which grows up to 30 seconds; a connected station stays as it is. Nothing goes into the audit log: only when the station tries changes.")]
    [Authorize(Policy = nameof(Capability.OperateStations))]
    [Mirrors("POST", "/api/online/{name}/retry")]
    public static CallToolResult RetryStation(
        [Description("The running station's name, as list_stations or read_state gives it.")] string name,
        StationSupervisor supervisor) =>
        ToolReply.Of(StationAnswers.Retry(supervisor, name));

    [McpServerTool(Name = "find_string_length", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("A text variable's declared length, found by writing values the PLC should refuse, where read_catalog says the PLC's protocol finds one; should the PLC take one, the variable changes and the answer says so (browse.written). The request and its answer go into the audit log.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Authorize(Policy = nameof(Capability.OperateStations))]
    [Mirrors("POST", "/api/plcs/{id}/length")]
    public static async Task<CallToolResult> FindStringLength(
        [Description("The PLC's id, as list_plcs gives it.")] string id,
        IHttpContextAccessor http,
        PlcBrowsing browsing,
        [Description("The variable's address, as browse_plc gives it.")] string? address = null,
        CancellationToken ct = default) =>
        ToolReply.Of(await StationAnswers.LengthAsync(browsing, id, address, ToolRequest.Actor(http), ct));

    private static async Task<CallToolResult> EditAsync(StationEditor editor, Func<StationEditor, Task<EditOutcome>> change)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return ToolReply.Of(StationAnswers.Edit(await change(editor)));
    }
}
