namespace DataRelay.WebStudio.Common;

// Where the MCP server answers. Shared because the audit log tells a change
// asked through it from one asked through the API, and the log does not know
// the MCP module.
public static class McpRoute
{
    public const string Path = "/mcp";
}
