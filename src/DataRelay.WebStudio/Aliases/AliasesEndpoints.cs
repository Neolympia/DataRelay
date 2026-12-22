using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Aliases;

// Pasted process logs told back from their aliases, as LogTranslator tells
// them.
public static class AliasesEndpoints
{
    // Some thousands of log lines: enough for what is pasted from a journal
    // or the event log, and a bound on what one request makes the server read.
    public const int MaxBodyBytes = 1024 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/aliases/translate", async (TranslateRequest body, HttpContext context, LogTranslator translator, CancellationToken ct) =>
                (await translator.TranslateAsync(body.Text, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.TranslateLogs)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
    }

    // A class, not a record: a record prints its fields, and this holds the
    // plant's names once translated.
    public sealed class TranslateRequest
    {
        public string? Text { get; init; }
    }
}
