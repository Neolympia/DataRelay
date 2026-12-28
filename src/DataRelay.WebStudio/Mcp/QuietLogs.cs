using DataRelay.Engine.Logs;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The entries the MCP server would write about nothing that went wrong,
// dropped, since lines that cry wolf teach whoever watches the logs to skip
// them; every other entry is logged as it was:
// - An answer the protocol has a word for (a tool that does not exist, a
//   person sent to the page) is an exception to the SDK, which logs every one
//   out of a call as an error of the tool, naming it as the caller did: a
//   guess written there would come out as the alias of what it names in the
//   plant. Only the SDK's entries that carry such an exception go.
// - Listing the tools, the SDK asks the authorization of each, to hide those
//   the role does not reach, and every one hidden is logged as an
//   authorization failed. Only the informational entries written while a
//   list is being made go: a call the role does not reach is still logged,
//   as on a route, and so is a warning or an error met while listing.
// It wraps the logger factory outside the aliases, which hand on no
// exception, and only drops entries, so nothing reaches a log unhidden.
public static class QuietLogs
{
    private const string Authorization = "Microsoft.AspNetCore.Authorization.DefaultAuthorizationService";

    private static readonly AsyncLocal<bool> Listing = new();

    public static IServiceCollection AddQuietLogs(this IServiceCollection services) =>
        services.WrapLoggerFactory((_, inner) => new Factory(inner));

    // Marks the list being made for everything it awaits, the SDK's own
    // filter of the tools included: added before it, it runs around it.
    public static McpRequestFilter<ListToolsRequestParams, ListToolsResult> WhileListing => next => async (context, ct) =>
    {
        Listing.Value = true;
        try
        {
            return await next(context, ct);
        }
        finally
        {
            Listing.Value = false;
        }
    };

    private static bool IsAnAnswer(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is McpProtocolException)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Factory(ILoggerFactory inner) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName)
        {
            ILogger logger = inner.CreateLogger(categoryName);
            return categoryName.StartsWith(McpEndpoints.SdkCategory, StringComparison.OrdinalIgnoreCase)
                ? new Logger(logger, (_, exception) => IsAnAnswer(exception))
                : categoryName == Authorization ? new Logger(logger, (level, _) => Listing.Value && level <= LogLevel.Information)
                : logger;
        }

        public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

        // The factory wrapped is the container's to dispose.
        public void Dispose()
        {
        }
    }

    private sealed class Logger(ILogger inner, Func<LogLevel, Exception?, bool> drops) : ForwardingLogger(inner)
    {
        public override void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!drops(logLevel, exception))
            {
                Inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
