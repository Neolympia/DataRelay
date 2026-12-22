using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Tests.StartOver;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticAssets;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// The routes of the running studio as the route table writes them ("GET
// /api/state"), with the capabilities each asks for, and the check every way
// beside the page makes against them: the MCP server's tools and the
// terminal's commands. The page's own files are not among them (one endpoint
// per file and encoding, as the build listed them): they are the page,
// public, and no tool or command could stand for them.
internal static class StudioRoutes
{
    public static async Task<IReadOnlyDictionary<string, string[]>> AllAsync()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        return Described(host.Service<EndpointDataSource>().Endpoints);
    }

    // The running studio's routes and those served before it, while the data
    // key is locked or will not open: a terminal reaches those phases over
    // the local channel as well. A route several phases serve is listed once.
    public static async Task<IReadOnlyDictionary<string, string[]>> OfEveryPhaseAsync()
    {
        var routes = new Dictionary<string, string[]>(await AllAsync(), StringComparer.Ordinal);
        using var folder = new LostKeyFolder();
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        DataSeal seal = folder.Seal(keeper);
        using var unlock = new KeyUnlock(seal, keeper, CheapHashing.KeySlots, TimeProvider.System);
        using var audit = new AuditLog(AuditLog.DirectoryIn(folder.Data), seal, TimeProvider.System);
        IReadOnlyList<SealedFolder> kept = StudioSeal.KeptIn(folder.Stations, folder.Secrets, folder.Data, seal);
        var listening = new Listening(LocalChannel.Of(folder.Data), "http://127.0.0.1:0", null);
        await using WebApplication locked = StudioApp.BuildLocked(unlock, kept, audit, folder.Data, listening, CheapHashing.ForKeyCopy);
        await using WebApplication lost = StudioApp.BuildLostKey(seal, kept, audit, folder.Data, listening, CheapHashing.ForKeyCopy);
        foreach (WebApplication phase in new[] { locked, lost })
        {
            foreach ((string route, string[] policies) in Described(((IEndpointRouteBuilder)phase).DataSources.SelectMany(source => source.Endpoints)))
            {
                routes.TryAdd(route, policies);
            }
        }

        return routes;
    }

    // Every route has exactly one place: something that mirrors it, or a
    // reason it has none; and every place names a route that exists.
    public static void AssertEachHasOnePlace(IReadOnlyDictionary<string, string[]> routes, IEnumerable<string> mirrored, IEnumerable<string> withReasons)
    {
        ArgumentNullException.ThrowIfNull(routes);
        string[] placed = [.. mirrored, .. withReasons];

        Assert.Empty(routes.Keys.Except(placed, StringComparer.Ordinal));
        Assert.Empty(placed.Except(routes.Keys, StringComparer.Ordinal));
        Assert.Equal(placed.Length, placed.Distinct(StringComparer.Ordinal).Count());
    }

    public static string[] PoliciesOf(IEnumerable<IAuthorizeData> data) =>
        [.. data.Select(each => each.Policy ?? "").Order(StringComparer.Ordinal)];

    private static Dictionary<string, string[]> Described(IEnumerable<Endpoint> endpoints) =>
        endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => !IsPageFile(endpoint))
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => (Route: $"{method} {Trimmed(endpoint.RoutePattern.RawText ?? "")}", Policies: PoliciesOf(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()))))
            .ToDictionary(route => route.Route, route => route.Policies, StringComparer.Ordinal);

    // A file the build listed, or, in a studio run from a build rather than
    // published, the catch-all that serves the page's folder as it is.
    private static bool IsPageFile(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<StaticAssetDescriptor>() is not null || endpoint.RoutePattern.RawText == "{**path:file}";

    // The route table keeps a group's trailing slash ("/api/users/"); the
    // lists write each route as a person would.
    private static string Trimmed(string route) => route.Length > 1 ? route.TrimEnd('/') : route;
}
