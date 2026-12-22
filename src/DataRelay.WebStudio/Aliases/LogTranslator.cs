using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Aliases;

// Process logs told back from their aliases with the dictionary of the
// running process, for the route and the MCP tool alike. A translation that
// tells any alias back is recorded before the text leaves, naming the aliases
// and never their values.
public sealed class LogTranslator(LogAliases aliases, AuditLog audit)
{
    public async Task<Reply> TranslateAsync(string? text, AuditActor actor, CancellationToken ct)
    {
        if (!aliases.Active || aliases.DictionaryWillNotOpen)
        {
            return Reply.No(
                new Refusal("aliases.unavailable", "The dictionary of the aliases does not open, so no alias can be told back. If it is damaged, DataRelay sets it aside at its next start."),
                StatusCodes.Status503ServiceUnavailable);
        }

        LogTranslation translation = aliases.Tell(text ?? string.Empty);
        var answer = new Translated { Text = translation.Text, ToldBack = translation.ToldBack.Count };
        if (translation.ToldBack.Count > 0)
        {
            await audit.RecordAsync(
                new AuditRecord(AuditAction.LogsTranslated, actor, Detail: string.Join(", ", translation.ToldBack)),
                ct);
        }

        return Reply.Ok(answer);
    }

    // A class, not a record: a record prints its fields, and this holds the
    // plant's names once translated.
    private sealed class Translated
    {
        public required string Text { get; init; }

        public required int ToldBack { get; init; }
    }
}
