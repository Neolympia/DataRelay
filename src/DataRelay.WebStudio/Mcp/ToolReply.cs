using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DataRelay.WebStudio.Common;
using ModelContextProtocol.Protocol;

namespace DataRelay.WebStudio.Mcp;

// A tool's answer, written as its route's is.
internal static class ToolReply
{
    // The web's defaults, enums by their names, and nulls kept, where the
    // SDK's own options would leave them out. Options made read-only need a
    // resolver.
    public static JsonSerializerOptions Json { get; } = Options();

    // The route's body, null where it sends none; or, where its status says
    // it failed, a tool error that carries that status and the very refusal
    // it sends (its code, its English message, its values), null where the
    // route sends no body: {"status": 404, "refusal": null}. A route whose
    // body is the same whatever happened (a station's errors) gives it as
    // the answer: {"status": 422, "answer": {...}}. So an AI reads what a
    // person's page reads and what whoever calls the API reads. An error
    // result and not an exception: the SDK logs every exception as a failure
    // of the server, and a refusal is none.
    public static CallToolResult Of(Reply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (!reply.Failed)
        {
            return Text(JsonSerializer.Serialize(reply.Value, Json), error: false);
        }

        return Text(
            reply.Value is { } answer
                ? JsonSerializer.Serialize(new { status = reply.Status, answer }, Json)
                : JsonSerializer.Serialize(new { status = reply.Status, refusal = reply.Refusal }, Json),
            error: true);
    }

    private static CallToolResult Text(string text, bool error) =>
        new() { Content = [new TextContentBlock { Text = text }], IsError = error };

    private static JsonSerializerOptions Options()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        StateJson.Configure(json);
        json.MakeReadOnly();
        return json;
    }
}
