using System.Reflection;
using DataRelay.WebStudio.Mcp;
using DataRelay.WebStudio.Tests.Common;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// An AI does through MCP what a person with the same role does through the
// studio: each route has its tool, or stands below with the reason it has none.
public sealed class McpParityTest
{
    // The routes no tool will ever mirror, each with why.
    private static readonly Dictionary<string, string> NeverATool = new(StringComparer.Ordinal)
    {
        ["GET /api/access"] = "Who is signed in and what they may do: an MCP client is listed only the tools its account may call.",
        ["POST /api/access/sign-in"] = "Signing in is a person's: a key is checked on every request instead.",
        ["POST /api/access/sign-out"] = "Signing out ends a session, and a key has none.",
        ["POST /api/access/password"] = "A person changes their own password; a service account has none.",
        ["POST /api/access/language"] = "The language of a person's page.",
        ["POST /api/access/motion"] = "Whether a person's page keeps still.",
        ["POST /api/search/knock"] = "What a PLC typed on the page offers, to fill the new station's choices; create_station takes the fields chosen.",
        ["POST /api/credentials/check"] = "A connection typed on the page with its password, which must not pass through an AI; check_credential asks for one that is kept.",
        ["POST /api/access/recover"] = "An owner's way back in, from a terminal on DataRelay's computer alone.",
        ["POST /api/access/setup"] = "The first account, made before any key exists.",
        ["POST /api/first-start/restore"] = "The first start's restore, before any key exists.",
        ["PUT /api/audit-copy"] = "Where the audit log is copied is the owner's alone, and no service account, the only way into MCP, is an owner.",
        ["DELETE /api/audit-copy"] = "Where the audit log is copied is the owner's alone, and no service account, the only way into MCP, is an owner.",
        ["GET /api/key-copy"] = "The key copy is the owner's alone, and no service account, the only way into MCP, is an owner; read_snapshot says when one is due.",
        ["POST /api/key-copy/export"] = "The key copy is the owner's alone, and no service account, the only way into MCP, is an owner.",
        ["POST /api/stations/{id}/approve"] = "A second person approves with their own account: an AI that proposes a change must not be who lets it through.",
        ["POST /api/four-eyes/on"] = "Whether a change takes two people is the owner's alone, and no service account, the only way into MCP, is an owner.",
        ["POST /api/four-eyes/off"] = "Whether a change takes two people is the owner's alone, and no service account, the only way into MCP, is an owner.",
        ["* /hub/live"] = "The page's live channel: the state is read with read_state.",
        ["* /hub/live/negotiate"] = "The page's live channel: the state is read with read_state.",
        ["GET /"] = "The page itself.",
        ["HEAD /"] = "The page itself.",
        ["GET {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "The page itself.",
        ["GET /api/catalog/controllers/{name}/page.js"] = "A controller's script for the page, which only a browser runs.",
        ["HEAD {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "The page itself.",
        ["POST /mcp"] = "The MCP server itself.",
        ["GET /mcp"] = "The MCP server's refusal of a stream it does not keep.",
        ["HEAD /mcp"] = "The MCP server's refusal of a stream it does not keep.",
    };

    // Every route of the running studio has exactly one place: a tool that
    // mirrors it, or the routes that never get one; and every place names a
    // route that exists. A new route with neither fails here, so the MCP
    // server cannot quietly fall behind the studio, nor keep a tool for a
    // route that is gone.
    [Fact]
    public async Task EveryRoute_HasATool_OrAReason()
    {
        StudioRoutes.AssertEachHasOnePlace(await StudioRoutes.AllAsync(), Tools().Select(tool => tool.Route), NeverATool.Keys);
    }

    // A tool asks for the very capabilities its route asks for, no more and
    // no fewer. Otherwise a role would do through MCP what it may not do in
    // the studio, or be kept from what it may.
    [Fact]
    public async Task EveryTool_AsksForItsRoutesCapabilities()
    {
        IReadOnlyDictionary<string, string[]> routes = await StudioRoutes.AllAsync();

        Assert.All(Tools(), tool => Assert.Equal(routes[tool.Route], tool.Policies));
    }

    // A tool says it only reads exactly when its route is a GET, so an AI's
    // client asks a person before any tool that changes something and never
    // before one that only reads.
    [Fact]
    public void EveryTool_IsReadOnly_ExactlyWhenItsRouteReads()
    {
        Assert.All(Tools(), tool => Assert.Equal(tool.Route.StartsWith("GET ", StringComparison.Ordinal), tool.ReadOnly));
    }

    private static IEnumerable<(string Route, string[] Policies, bool ReadOnly)> Tools()
    {
        return typeof(McpEndpoints).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(method =>
            {
                MirrorsAttribute mirrors = method.GetCustomAttribute<MirrorsAttribute>()
                    ?? throw new InvalidOperationException($"{method.DeclaringType?.Name}.{method.Name} names no route it mirrors.");
                Attribute[] access = [.. method.DeclaringType!.GetCustomAttributes(inherit: true).Concat(method.GetCustomAttributes(inherit: true)).OfType<Attribute>()];
                if (access.OfType<IAllowAnonymous>().Any())
                {
                    throw new InvalidOperationException($"{method.DeclaringType.Name}.{method.Name} lets anyone with a key call it.");
                }

                return ($"{mirrors.Method} {mirrors.Route}", StudioRoutes.PoliciesOf(access.OfType<IAuthorizeData>()), method.GetCustomAttribute<McpServerToolAttribute>()!.ReadOnly);
            });
    }
}
