using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Search;

// The search of devices a new station can be made for. Reading it asks for
// the right to make one as starting it does: what it shows is the plant's
// network. It is read again while it runs rather than pushed on the live
// channel, which is open to whoever may only watch the state.
public static class SearchEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/search", async (PlcSearch search, CancellationToken ct) => (await search.ReadAsync(ct)).ToResult())
            .Requires(Capability.EditConfiguration)
            .WithMetadata(AskedByThePageItself.Mark);

        RouteGroupBuilder changes = app.MapGroup("/api/search").TakesASmallBody();

        // The body is optional: without one, this computer's networks.
        changes.MapPost("/", async (SearchAsked? body, HttpContext context, PlcSearch search, CancellationToken ct) =>
            (await search.StartAsync(body?.Ranges, body?.Fields, AuditActor.Of(context), ct)).ToResult()).Requires(Capability.EditConfiguration);

        changes.MapPost("/stop", async (PlcSearch search, CancellationToken ct) =>
            (await search.StopAsync(ct)).ToResult()).Requires(Capability.EditConfiguration);

        // Whoever may make a station may ask what answers where its PLC is.
        changes.MapPost("/knock", async (KnockAsked? body, PlcKnocking knocking, CancellationToken ct) =>
            (await knocking.KnockAsync(body?.Protocol, body?.Address, ct)).ToResult()).Requires(Capability.EditConfiguration);
    }

    public sealed record KnockAsked(string? Protocol, string? Address);

    // Fields holds what was typed for each probe, by its name and then by the
    // keys of its fields.
    public sealed record SearchAsked(IReadOnlyList<AskedRange>? Ranges, IReadOnlyDictionary<string, Dictionary<string, string?>?>? Fields);

    public sealed record AskedRange(string? First, string? Last);
}
