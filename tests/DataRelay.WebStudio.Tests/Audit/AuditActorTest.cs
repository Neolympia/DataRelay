using System.Security.Claims;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

public sealed class AuditActorTest
{
    // A change asked with a key through the MCP server is recorded as the
    // key's through MCP ("mcp:" and the key's id), and the same key on any
    // other route, a path that only begins like /mcp included, as the key's
    // own ("key:" and its id). Tried with /mcp, /mcp/, /mcpx and an API
    // route. Otherwise the log could not tell what an AI did from what the
    // system holding the key did itself.
    [Theory]
    [InlineData("/mcp", "mcp:k1")]
    [InlineData("/mcp/", "mcp:k1")]
    [InlineData("/mcpx", "key:k1")]
    [InlineData("/api/stations/line1", "key:k1")]
    public void AKey_IsRecordedAsUsedThroughMcp_OnlyOnMcp(string path, string via)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "Assistant"), new Claim(StudioClaims.Key, "k1")], ApiKeyHandler.SchemeName))
        };
        context.Request.Path = path;

        AuditActor actor = AuditActor.Of(context);

        Assert.Equal(("Assistant", via), (actor.Name, actor.Via));
    }
}
