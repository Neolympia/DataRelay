using System.Text.Json;
using System.Text.RegularExpressions;

namespace DataRelay.WebStudio.Common;

// A route's argument that will not bind answers with the refusal naming it,
// where the framework alone answers 400 with no body. It needs the routes to
// throw on a bad request (RouteHandlerOptions.ThrowOnBadRequest), and the
// framework names the parameter only in its English message, the last word
// inside the quotes: `Failed to bind parameter "DateTimeOffset? from" from
// "x".`. A JSON body that fails within one of its fields, a value of the
// wrong type or cut short there, names that field, as its MCP tool names the
// argument: the reader's path starts with it (`$.roles[0]`). Any other bad
// request keeps its status, still with no body.
public sealed partial class MalformedGuard(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
        {
            Match field = Field().Match((ex.InnerException as JsonException)?.Path ?? string.Empty);
            Match parameter = field.Success ? field : Parameter().Match(ex.Message);
            await (parameter.Success
                ? Malformed.Parameter(parameter.Groups["name"].Value).ToResult()
                : Results.StatusCode(ex.StatusCode)).ExecuteAsync(context);
        }
    }

    [GeneratedRegex("""parameter "[^"]*?(?<name>\w+)"(?= )""")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"^\$\.(?<name>\w+)")]
    private static partial Regex Field();
}
