using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// A tool says no as its route does, with the same status and the same
// refusal, so an AI meets what a person meets and debugs from the same
// answer. Left to the SDK, a role that does not reach is a protocol error, an
// argument that does not read and a log that cannot be written are a bare
// "An error occurred".
internal static class ToolGuard
{
    // A role that does not reach answers 403, as the route's authorization
    // does, where the SDK's check answers with a protocol error. The SDK
    // asks the capability in its pipeline of alternate results, before any
    // ordinary filter, so this one goes first in that pipeline; the SDK's
    // check, after it, agrees. That pipeline is experimental in the SDK
    // (MCPEXP002): should it change, the tests of a refused role fail. A
    // name that matches no tool is told as the SDK would, but without the
    // name: the SDK logs its own error, and whatever a caller can put in a log
    // comes out as the alias it has there.
#pragma warning disable MCPEXP002 // The only place before the SDK's own check of the capability.
    public static void AskFirst(McpRequestFilters filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        filters.CallToolWithAlternateFilters.Insert(0, async (context, next, ct) =>
            context.MatchedPrimitive is not McpServerTool tool ? throw new McpProtocolException("Unknown tool.", McpErrorCode.InvalidParams)
            : await AllowedAsync(context, tool) ? await next(context, ct)
            : ToolReply.Of(Reply.Forbidden));
    }
#pragma warning restore MCPEXP002

    // What the tool throws, answered as the route's middleware answers it.
    // The SDK reads the arguments before the tool runs, and its exception
    // names none: the one at fault is found by reading each again. An
    // exception with every argument sound is no refusal and goes on to the
    // SDK.
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Errors => next => async (context, ct) =>
    {
        try
        {
            return await next(context, ct);
        }
        catch (AuditUnavailableException ex)
        {
            return ToolReply.Of(AuditGuard.Refused(Services(context).GetRequiredService<ILogger<AuditGuard>>(), ex));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException
            && context.MatchedPrimitive is McpServerTool tool
            && ArgumentAtFault(tool, context) is { } name)
        {
            return ToolReply.Of(Malformed.Parameter(name));
        }
    };

    // The tool's authorization, asked as a route asks its own. A tool without
    // one is refused: every tool mirrors a route, and every route a key
    // reaches asks at least for a signed-in caller, most for a capability.
    private static async Task<bool> AllowedAsync<TParams>(RequestContext<TParams> context, McpServerTool tool)
    {
        IServiceProvider services = Services(context);
        AuthorizationPolicy? policy = await AuthorizationPolicy.CombineAsync(
            services.GetRequiredService<IAuthorizationPolicyProvider>(),
            tool.Metadata.OfType<IAuthorizeData>());
        return policy is not null
            && (await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(context.User ?? new ClaimsPrincipal(), policy)).Succeeded
            && StillHolds(services, context.User, tool);
    }

    // The capabilities the tool asks, looked up again: the policy is asked of
    // the caller as they were when the request began, before its body.
    private static bool StillHolds(IServiceProvider services, ClaimsPrincipal? caller, McpServerTool tool) =>
        caller is not null
        && services.GetRequiredService<CapabilitiesNow>()(caller) is { } now
        && tool.Metadata.OfType<IAuthorizeData>().All(asked => asked.Policy is not { } name || (Enum.TryParse(name, out Capability capability) && now.Contains(capability)));

    private static IServiceProvider Services<TParams>(RequestContext<TParams> context) =>
        context.Services ?? throw new InvalidOperationException("An MCP request without its request's services.");

    // A required argument missing or null, or one that does not read as its
    // parameter's type, with the options the SDK reads them with. Only the
    // arguments the tool shows its client count: a key named after a service
    // the SDK fills itself is ignored by the SDK, and so here.
    private static string? ArgumentAtFault(McpServerTool tool, RequestContext<CallToolRequestParams> context)
    {
        if (tool.Metadata.OfType<MethodInfo>().FirstOrDefault() is not { } method)
        {
            return null;
        }

        JsonElement schema = tool.ProtocolTool.InputSchema;
        IDictionary<string, JsonElement> arguments = context.Params?.Arguments ?? new Dictionary<string, JsonElement>();
        IEnumerable<string> required = schema.TryGetProperty("required", out JsonElement names)
            ? names.EnumerateArray().Select(name => name.GetString() ?? string.Empty)
            : [];
        if (required.FirstOrDefault(name => !arguments.TryGetValue(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) is { } missing)
        {
            return missing;
        }

        HashSet<string> shown = schema.TryGetProperty("properties", out JsonElement properties)
            ? [.. properties.EnumerateObject().Select(property => property.Name)]
            : [];
        return method.GetParameters()
            .Where(parameter => parameter.Name is { } name
                && shown.Contains(name)
                && arguments.TryGetValue(name, out JsonElement value)
                && !Reads(value, parameter.ParameterType))
            .Select(parameter => parameter.Name)
            .FirstOrDefault();
    }

    private static bool Reads(JsonElement value, Type type)
    {
        try
        {
            JsonSerializer.Deserialize(value, type, ToolReply.Json);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return false;
        }
    }
}
