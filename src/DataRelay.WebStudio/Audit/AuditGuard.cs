using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Audit;

// A change the log could not record is refused, whichever endpoint it came
// through. The answer is 503 - the fault is the server's, and it passes once
// the disk has room or the folder its permissions back - and it goes to the
// operating log too, since the person refused is rarely the one who can fix
// the machine.
public sealed partial class AuditGuard(RequestDelegate next, ILogger<AuditGuard> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (AuditUnavailableException ex) when (!context.Response.HasStarted)
        {
            await Refused(logger, ex).ToResult().ExecuteAsync(context);
        }
    }

    // The answer and the log line, for whatever runs outside this middleware
    // (an MCP tool, whose server catches what it throws).
    public static Reply Refused(ILogger<AuditGuard> logger, AuditUnavailableException exception)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(exception);
        Log.Unavailable(logger, exception);
        return Reply.No(new Refusal("audit.unavailable", exception.Message), StatusCodes.Status503ServiceUnavailable);
    }

    private static partial class Log
    {
        [LoggerMessage(6200, LogLevel.Error, "A request was refused because the audit log cannot be written or read.")]
        public static partial void Unavailable(ILogger logger, Exception exception);
    }
}
