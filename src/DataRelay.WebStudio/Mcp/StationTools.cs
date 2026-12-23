using System.ComponentModel;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.FourEyes;
using DataRelay.WebStudio.Stations;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The stations as the editor reads them, offline and online. The tools that
// reach a PLC or a database say so (OpenWorld): their answer depends on
// equipment outside DataRelay.
[McpServerToolType]
public static class StationTools
{
    private const string StationId = "The station's id, as list_stations gives it.";
    private const string VersionNumber = "The version's number, as list_station_versions gives it.";

    [McpServerTool(Name = "read_configuration", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Where the station files are read from, and the files that could not run when DataRelay started, each with the field and the reason.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/configuration")]
    public static object ReadConfiguration(EngineStartup configuration) =>
        StationAnswers.Configuration(configuration);

    [McpServerTool(Name = "list_stations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Every station: its name, endpoint and transactions from the saved (offline) file, what is wrong with that file, whether the station is running (online), whether the running one differs from the saved one, and, with four eyes on (read_four_eyes), whether the saved file waits for somebody's approval before it can be applied (approval, null when it needs none).")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations")]
    public static Task<object> ListStations(StationOverview overview, CancellationToken ct) =>
        StationAnswers.ListAsync(overview, ct);

    [McpServerTool(Name = "read_station", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("One station's saved (offline) file and the one running (online), as JSON, with the saved file's stamp, which save_station asks for, its errors and warnings, and, with four eyes on (read_four_eyes), who saved it since it was last applied and who approved it (approval, null when it needs none).")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations/{id}")]
    public static async Task<CallToolResult> ReadStation([Description(StationId)] string id, StationOverview overview, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return ToolReply.Of(Reply.OkOrNotFound(await overview.GetAsync(id, ct)));
    }

    [McpServerTool(Name = "compare_station", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What differs between a station's saved (offline) file and the one running (online): what applying the saved one would change.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations/{id}/compare")]
    public static async Task<CallToolResult> CompareStation([Description(StationId)] string id, StationOverview overview, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return ToolReply.Of(Reply.OkOrNotFound(await overview.CompareAsync(id, ct)));
    }

    [McpServerTool(Name = "read_four_eyes", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Whether four eyes are on, so that a saved file can be applied only once a person who did not save it has approved it, and how many people can approve. The approval is given by a person signed in to the studio, never through a key, and so never by an AI: once save_station has kept a change, tell the person which station waits for approval. Going back to a version (apply_station_version) needs none.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/four-eyes")]
    public static FourEyesView ReadFourEyes(FourEyesSwitch fourEyes, UserStore users) => FourEyesView.Of(fourEyes, users);

    [McpServerTool(Name = "list_station_versions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Every version of a station, the newest first: one for each time it was applied, with its number, who applied it, when, why, who approved it and the version it was made from when somebody went back to one (origin, null when the version's file will not open), and whether it is the one running (online). A deleted station keeps its versions.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations/{id}/versions")]
    public static CallToolResult ListStationVersions([Description(StationId)] string id, StationVersions versions) =>
        ToolReply.Of(StationAnswers.Versions(versions, id));

    [McpServerTool(Name = "read_station_version", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("One version of a station: the exact text it was applied with, as JSON, with who applied it, when and why.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations/{id}/versions/{number}")]
    public static CallToolResult ReadStationVersion([Description(StationId)] string id, [Description(VersionNumber)] int number, StationVersions versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return ToolReply.Of(versions.Read(id, number));
    }

    [McpServerTool(Name = "compare_station_version", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What differs between a version of a station and what runs (online), which is what going back to it would change, and between the version and the saved file (offline); null for a side there is not.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/stations/{id}/versions/{number}/compare")]
    public static async Task<CallToolResult> CompareStationVersion([Description(StationId)] string id, [Description(VersionNumber)] int number, StationVersions versions, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return ToolReply.Of(await versions.CompareAsync(id, number, ct));
    }

    [McpServerTool(Name = "read_catalog", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The pieces DataRelay has: each controller (a station's \"controller\") with its label and PLC types, and each protocol (the section of a station's \"plc\" part) with its label, the path its section's errors carry, the controllers it speaks to, the most elements of an array it carries, the intervals an Overclock may read at, whether it finds a text's length (find_string_length) and keeps PLC certificates, and the fields of its section: the address and the others, with the values each takes and the path its errors carry; and each provider (the section of a station's \"database\" part) with its label, the path its section's errors carry and the label of its parameters' type; and each probe a search of devices goes through, with its label and what it asks for a search.")]
    [Authorize]
    [Mirrors("GET", "/api/catalog")]
    public static object ReadCatalog(PieceCatalog catalog, PlcProtocols running) => StationAnswers.Catalog(catalog, running);

    [McpServerTool(Name = "read_transaction_schema", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The JSON Schema of a transaction: the blocks of its program and what each may say, with the PLC types of the controller named.")]
    [Authorize(Policy = nameof(Capability.ViewConfiguration))]
    [Mirrors("GET", "/api/schema/transaction")]
    public static CallToolResult ReadTransactionSchema(
        TransactionSchemas schemas,
        [Description("The station's controller, as read_catalog names it; without it the schema names no PLC type.")] string? controller = null)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        if (controller is null)
        {
            return Schema(schemas.Neutral);
        }

        return schemas.Of(controller) is { } schema ? Schema(schema) : ToolReply.Of(TransactionSchemas.Unknown(controller));
    }

    private static CallToolResult Schema(string schema) => new() { Content = [new TextContentBlock { Text = schema }] };

    [McpServerTool(Name = "read_procedure_signature", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("A stored procedure's parameters as the station's database declares them, read with the station's credential, and whether DataRelay can pass each one.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("GET", "/api/stations/{id}/signature")]
    public static async Task<CallToolResult> ReadProcedureSignature(
        [Description(StationId)] string id,
        ProcedureSignatures signatures,
        [Description("The stored procedure, as schema.name or name; without it the answer is the route's refusal signature.noProcedureName.")] string? procedure = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        return ToolReply.Of(StationAnswers.Signature(await signatures.ReadAsync(id, procedure, ct), procedure));
    }

    [McpServerTool(Name = "list_plcs", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("The PLCs whose tags can be browsed, one per station with a saved file, each with its endpoint and whether it can be reached now.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("GET", "/api/plcs")]
    public static Task<object> ListPlcs(PlcBrowsing browsing, CancellationToken ct) =>
        StationAnswers.PlcsAsync(browsing, ct);

    [McpServerTool(Name = "browse_plc", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("One level of a PLC's tree, as its protocol browses it: the children of a node, or of the root when no node is given, each with the PLC's name for its type, the type a transaction would give it (null when DataRelay cannot read or write it) and whether it has children; truncated says the level was cut short.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("GET", "/api/plcs/{id}/children")]
    public static async Task<CallToolResult> BrowsePlc(
        [Description("The PLC's id, as list_plcs gives it.")] string id,
        PlcBrowsing browsing,
        [Description("The address of the node whose children to list, as a previous answer gives it; none for the root.")] string? address = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(browsing);
        return ToolReply.Of(StationAnswers.Children(await browsing.ChildrenAsync(id, address, ct)));
    }
}
