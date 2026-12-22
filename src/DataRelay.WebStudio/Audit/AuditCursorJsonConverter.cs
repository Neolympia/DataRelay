using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataRelay.WebStudio.Audit;

// A cursor travels as the text it is written as, so the page and an
// assistant hand back what they were given without knowing what is in it.
// Public, as the attribute naming it is what makes it.
public sealed class AuditCursorJsonConverter : JsonConverter<AuditCursor>
{
    public override AuditCursor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        AuditCursor.TryParse(reader.GetString(), out AuditCursor? cursor)
            ? cursor
            : throw new JsonException("Not a page of the audit log: pass the next of the page before.");

    public override void Write(Utf8JsonWriter writer, AuditCursor value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value.ToString());
    }
}
