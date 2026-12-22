using System.ComponentModel;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Search;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The search of devices a new station can be made for. What a person may
// type for a probe is left out: it may be a password, which no tool takes
// (AdminTools).
[McpServerToolType]
public static class SearchTools
{
    [McpServerTool(Name = "read_device_search", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The search of devices as it stands, running or ended some minutes ago at most, null when there is none: its state, where it looks and how far it is, and each device found with its controller, model, order number, firmware, name, addresses and MAC, the protocols that answered there, and whether a station can be made for it (state Ready) or why not, with the station that already reaches it.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("GET", "/api/search")]
    public static async Task<CallToolResult> ReadDeviceSearch(PlcSearch search, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(search);
        return ToolReply.Of(await search.ReadAsync(ct));
    }

    [McpServerTool(Name = "start_device_search", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Begins a search of devices on this computer's networks, and in the ranges given, unless one is running, which is everybody's (began is then false). It only reads, at a low pace, and takes up to ten minutes: read_device_search follows it. The audit log keeps who began it and where it goes.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("POST", "/api/search")]
    public static async Task<CallToolResult> StartDeviceSearch(
        IHttpContextAccessor http,
        PlcSearch search,
        [Description("Ranges of IPv4 addresses to search beyond this computer's networks, at most 8, each of at most 1024 addresses, both ends included.")] IReadOnlyList<SearchEndpoints.AskedRange>? ranges = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        return ToolReply.Of(await search.StartAsync(ranges, fields: null, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "stop_device_search", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Stops the search of devices, for everybody; what it found is kept some minutes. The answer is the search as read_device_search gives it.")]
    [Authorize(Policy = nameof(Capability.EditConfiguration))]
    [Mirrors("POST", "/api/search/stop")]
    public static async Task<CallToolResult> StopDeviceSearch(PlcSearch search, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(search);
        return ToolReply.Of(await search.StopAsync(ct));
    }
}
