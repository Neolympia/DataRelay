using System.Text.Json;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// Offline, online and the comparison between them, over HTTP. Every endpoint
// names the capability it needs. Whoever asks for a change is taken from the
// request itself and goes into the audit log with it; a change to what runs
// on the plant also has to carry a reason.
public static class StationEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/configuration", (EngineStartup configuration) => StationAnswers.Configuration(configuration))
            .Requires(Capability.ViewConfiguration);

        app.MapGet("/api/stations", async (StationOverview overview, CancellationToken ct) => Results.Ok(await StationAnswers.ListAsync(overview, ct)))
            .Requires(Capability.ViewConfiguration)
            .WithMetadata(AskedByThePageItself.Mark);

        app.MapGet("/api/stations/{id}", async (string id, StationOverview overview, CancellationToken ct) =>
            Reply.OkOrNotFound(await overview.GetAsync(id, ct)).ToResult())
            .Requires(Capability.ViewConfiguration);

        app.MapGet("/api/stations/{id}/compare", async (string id, StationOverview overview, CancellationToken ct) =>
            Reply.OkOrNotFound(await overview.CompareAsync(id, ct)).ToResult())
            .Requires(Capability.ViewConfiguration);

        app.MapGet("/api/stations/{id}/versions", (string id, StationVersions versions) => StationAnswers.Versions(versions, id).ToResult())
            .Requires(Capability.ViewConfiguration);

        app.MapGet("/api/stations/{id}/versions/{number}", (string id, int number, StationVersions versions) => versions.Read(id, number).ToResult())
            .Requires(Capability.ViewConfiguration);

        app.MapGet("/api/stations/{id}/versions/{number}/compare", async (string id, int number, StationVersions versions, CancellationToken ct) =>
            (await versions.CompareAsync(id, number, ct)).ToResult())
            .Requires(Capability.ViewConfiguration);

        // To every account signed in, whatever it may do: the catalog tells
        // the product compiled in, not this installation, and every part of
        // the page names the pieces by it, the audit log and the certificates
        // as much as the stations.
        app.MapGet("/api/catalog", (PieceCatalog catalog, PlcProtocols running) => Results.Ok(StationAnswers.Catalog(catalog, running)))
            .RequireAuthorization();

        // A controller's script for the page, to the same accounts: it is
        // part of the product, as the page is.
        app.MapGet("/api/catalog/controllers/{name}/page.js", (string name, PieceCatalog catalog) => StationAnswers.Page(catalog, name))
            .WithMetadata(new ImportedByThePage(), AskedByThePageItself.Mark)
            .RequireAuthorization();

        app.MapGet("/api/schema/transaction", (string? controller, TransactionSchemas schemas) =>
            controller is null ? Results.Text(schemas.Neutral, "application/schema+json")
            : schemas.Of(controller) is { } schema ? Results.Text(schema, "application/schema+json")
            : TransactionSchemas.Unknown(controller).ToResult())
            .Requires(Capability.ViewConfiguration);

        // Reads only, yet asks for the right to edit: it is there to fill an
        // execute block, and it reaches the database with the station's
        // credential.
        app.MapGet("/api/stations/{id}/signature", async (string id, string? procedure, ProcedureSignatures signatures, CancellationToken ct) =>
            StationAnswers.Signature(await signatures.ReadAsync(id, procedure, ct), procedure).ToResult()).Requires(Capability.EditConfiguration);

        // The PLCs the transaction editor can pick tags from, and a level of
        // one's tree. Read only, yet they ask for the right to edit, as the
        // signature above: they are there to fill a block, and they open a
        // session on the PLC, of which a controller has only a few.
        app.MapGet("/api/plcs", async (PlcBrowsing browsing, CancellationToken ct) => Results.Ok(await StationAnswers.PlcsAsync(browsing, ct)))
            .Requires(Capability.EditConfiguration)
            .WithMetadata(AskedByThePageItself.Mark);

        app.MapGet("/api/plcs/{id}/children", async (string id, string? address, PlcBrowsing browsing, CancellationToken ct) =>
            StationAnswers.Children(await browsing.ChildrenAsync(id, address, ct)).ToResult()).Requires(Capability.EditConfiguration);

        app.MapPost("/api/stations", async (NewStation body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.CreateAsync(body.Name, body.Endpoint, body.Controller, body.Fields, AuditActor.Of(context), ct)).ToResult()).TakesASmallBody().Requires(Capability.EditConfiguration);

        app.MapPut("/api/stations/{id}", async (string id, JsonElement body, string? stamp, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.SaveAsync(id, body, stamp, AuditActor.Of(context), ct)).ToResult()).Requires(Capability.EditConfiguration);

        // A POST rather than a DELETE, for the reason it carries, as taking
        // a station offline below.
        app.MapPost("/api/stations/{id}/delete", async (string id, ChangeReason? body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.DeleteAsync(id, AuditActor.Of(context), body?.Reason, ct)).ToResult()).TakesASmallBody().Requires(Capability.EditConfiguration);

        // The body is optional so that a request without one reaches the
        // editor and is told a reason is missing, rather than failing to bind.
        app.MapPost("/api/stations/{id}/apply", async (string id, ApplyRequest? body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.ApplyAsync(id, body?.Stamp, AuditActor.Of(context), body?.Reason, ct)).ToResult()).TakesASmallBody().Requires(Capability.ApplyConfiguration);

        app.MapPost("/api/stations/{id}/approve", async (string id, ApproveRequest? body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.ApproveAsync(id, body?.Stamp, AuditActor.Of(context), ct)).ToResult()).TakesASmallBody().Requires(Capability.ApproveStations);

        app.MapPost("/api/stations/{id}/versions/{number}/apply", async (string id, int number, ChangeReason? body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.ApplyVersionAsync(id, number, AuditActor.Of(context), body?.Reason, ct)).ToResult()).TakesASmallBody().Requires(Capability.ApplyConfiguration);

        // A string's declared length, found by writes the PLC refuses: they
        // reach the plant, so the request asks also for the right to operate
        // the stations, and is a change in the studio's own sense.
        app.MapPost("/api/plcs/{id}/length", async (string id, LengthRequest? body, HttpContext context, PlcBrowsing browsing, CancellationToken ct) =>
            (await StationAnswers.LengthAsync(browsing, id, body?.Address, AuditActor.Of(context), ct)).ToResult())
            .TakesASmallBody().Requires(Capability.EditConfiguration).Requires(Capability.OperateStations);

        // A POST rather than a DELETE: the request carries a reason, and a
        // body on a DELETE has no meaning HTTP defines, so proxies may drop it.
        app.MapPost("/api/online/{name}/take-offline", async (string name, ChangeReason? body, HttpContext context, StationEditor editor, CancellationToken ct) =>
            StationAnswers.Edit(await editor.TakeOfflineAsync(RouteName.InPath(name), AuditActor.Of(context), body?.Reason, ct)).ToResult()).TakesASmallBody().Requires(Capability.ApplyConfiguration);

        // Whoever operates the stations may have one try again now rather
        // than at the end of its wait: it reaches the PLC, as the station
        // would by itself moments later, and changes nothing it does.
        app.MapPost("/api/online/{name}/retry", (string name, StationSupervisor supervisor) =>
            StationAnswers.Retry(supervisor, RouteName.InPath(name)).ToResult()).Requires(Capability.OperateStations);
    }

    // Fields holds the protocol's fields a person chose, by their keys; the
    // others are as the protocol advises.
    public sealed record NewStation(string? Name, string? Endpoint, string? Controller, IReadOnlyDictionary<string, string?>? Fields = null);

    // Stamp is the saved file's that was looked at, as the comparison gives it.
    public sealed record ApproveRequest(string? Stamp);

    public sealed record ApplyRequest(string? Reason, string? Stamp);

    public sealed record LengthRequest(string? Address);
}
