using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Mcp;

// The HTTP request a tool runs within: the server is stateless, so every
// call is one request, and who asked and from where are read from it as a
// route reads them.
internal static class ToolRequest
{
    public static HttpContext Of(IHttpContextAccessor http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.HttpContext ?? throw new InvalidOperationException("An MCP tool runs within its request.");
    }

    // Who goes into the audit log: the key's account, through MCP with the
    // key's id.
    public static AuditActor Actor(IHttpContextAccessor http) => AuditActor.Of(Of(http));
}
