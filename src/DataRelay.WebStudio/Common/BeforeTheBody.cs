namespace DataRelay.WebStudio.Common;

// Asks a route that carries RefusedBeforeTheBody whether the request may go
// on, before anything reads its body: a route bound to a body reads it whole
// before its own first line.
public sealed class BeforeTheBody(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetEndpoint()?.Metadata.GetMetadata<RefusedBeforeTheBody>()?.Why(context) is { } refusal
            ? refusal.ExecuteAsync(context)
            : next(context);
    }
}
