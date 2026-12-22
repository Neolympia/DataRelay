using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A person at a terminal does what a person does on the page: each route has
// its command, or stands below with the reason it has none.
public sealed class CommandParityTest
{
    // The routes no command will ever mirror, each with why.
    private static readonly Dictionary<string, string> NeverACommand = new(StringComparer.Ordinal)
    {
        ["GET /api/access"] = "Asked by every command before anything else, to find DataRelay and the phase of its start.",
        ["POST /api/access/sign-in"] = "Every command signs in by itself.",
        ["POST /api/access/sign-out"] = "Every command closes its session by itself.",
        ["POST /api/access/language"] = "The language of a person's page; the terminal speaks English.",
        ["POST /api/access/motion"] = "Whether a person's page keeps still; the terminal never moves.",
        ["POST /api/search/knock"] = "What a PLC typed on the page offers, to fill the new station's choices; the terminal's stations new takes the protocol's advice.",
        ["POST /api/credentials/check"] = "A connection tried before it is kept, from the window that fills it in; the terminal sets one and then checks it.",
        ["GET /api/catalog"] = "What the station editor offers while a station is written; a station file says it whole.",
        ["GET /api/catalog/controllers/{name}/page.js"] = "A controller's script for the page, which only a browser runs.",
        ["GET /api/schema/transaction"] = "The schema the page's transaction editor checks as one types.",
        ["* /hub/live"] = "The page's live channel: state --watch reads the state again.",
        ["* /hub/live/negotiate"] = "The page's live channel: state --watch reads the state again.",
        ["GET /"] = "The page itself.",
        ["HEAD /"] = "The page itself.",
        ["GET {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "The page itself.",
        ["HEAD {*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}"] = "The page itself.",
        ["POST /mcp"] = "The MCP server, for an AI's client.",
        ["GET /mcp"] = "The MCP server, for an AI's client.",
        ["HEAD /mcp"] = "The MCP server, for an AI's client.",
    };

    // Every route of every phase of the start, the running studio's and
    // those served while the data key is locked or will not open, has
    // exactly one place: a command, or a command's subcommand, that mirrors
    // it, or a reason it has none; and every
    // place names a route that exists. A new route with none fails here, so
    // the terminal cannot quietly fall behind the page, nor keep a command
    // for a route that is gone.
    [Fact]
    public async Task EveryRoute_HasACommand_OrAReason()
    {
        StudioRoutes.AssertEachHasOnePlace(await StudioRoutes.OfEveryPhaseAsync(), Mirrored(), [.. NeverACommand.Keys]);
    }

    private static IEnumerable<string> Mirrored()
    {
        Terminal terminal = new(TextReader.Null, TextWriter.Null, TextWriter.Null, _ => null);
        return ClientCommands.All(ChannelAddress.Of(Path.GetTempPath()), terminal).SelectMany(MirroredBy);
    }

    private static IEnumerable<string> MirroredBy(RouteCommand command) =>
        command.Mirrors.Concat(command.Subcommands.OfType<RouteCommand>().SelectMany(MirroredBy));
}
