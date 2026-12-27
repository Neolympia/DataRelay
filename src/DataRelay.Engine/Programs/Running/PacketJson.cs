using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Running;

// A packet as it crosses into the database and back: one JSON object, a key
// per value. Numbers and bits stay numbers and true/false, text is a string,
// dates and times are ISO 8601, an array of bytes is base64, any other array
// is a JSON array of its elements, and a PLC TIME is its milliseconds, as a
// parameter receives it elsewhere. Keys are matched without regard to case,
// as every name in DataRelay is.
public static class PacketJson
{
    // Escapes what JSON requires, and characters beyond the Basic
    // Multilingual Plane (emoji) as surrogate pairs, which JSON allows and
    // its readers take back. The default encoder also escapes every other
    // non-ASCII character as \uXXXX, six characters for one, so a packet of
    // text in another alphabet would reach the database six times its size;
    // what it leaves alone matters only to JSON pasted into HTML, and a
    // packet only ever goes to a database as a parameter.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // The longest packet taken back, in characters: 4 MB, two bytes for each,
    // far past any real one. A database client reads the whole value whatever
    // size it is asked for, and reading it as JSON takes several times as much
    // again; the process that would run out of memory serves every station.
    internal const int MaxReturned = 2 * 1024 * 1024;

    public static string Write(IReadOnlyList<PacketValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (PacketValue value in values)
            {
                writer.WritePropertyName(value.Name);
                WriteValue(writer, value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // What a procedure returned, as an object to take values from. Anything
    // else - not JSON, JSON that is not an object, nothing at all - is a
    // packet the tags cannot be fed from. The parameter is named as the
    // database's own messages write it.
    internal static ReturnedPacket ReadObject(string? text, string shownParameter)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw Error(ErrorCode.PacketNotJson, $"{shownParameter} came back empty.");
        }

        if (text.Length > MaxReturned)
        {
            throw Error(ErrorCode.PacketTooLarge, string.Create(CultureInfo.InvariantCulture, $"{shownParameter} holds {text.Length} characters; at most {MaxReturned} are taken. Return only what the tags need."));
        }

        try
        {
            JsonElement root = JsonElement.Parse(text);
            return root.ValueKind == JsonValueKind.Object
                ? new ReturnedPacket(text, root)
                : throw Error(ErrorCode.PacketNotJson, $"{shownParameter} holds a JSON {root.ValueKind}, not an object.");
        }
        catch (JsonException ex)
        {
            throw Error(ErrorCode.PacketNotJson, $"{shownParameter}: {ex.Message}", ex);
        }
    }

    // The value for one tag, converted to the CLR type its PLC type maps to;
    // an array, to an array of that type with exactly the tag's elements.
    internal static object Take(ReturnedPacket packet, string key, DatumShape shape)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(key);

        if (!packet.Values.TryGetValue(key, out JsonElement value))
        {
            throw Error(ErrorCode.PacketKeyMissing, $"'{key}' is not in the packet.");
        }

        if (shape.Elements is { } elements && !shape.Type.ArrayIsBinary)
        {
            if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != elements)
            {
                throw Error(ErrorCode.ValueNotConvertible, $"'{key}' holds {Abridged(value)}, which is no array of exactly {elements} {shape.Type}.");
            }

            var array = Array.CreateInstance(shape.Type.HeldIn, elements);
            int i = 0;
            foreach (JsonElement element in value.EnumerateArray())
            {
                array.SetValue(TakeOne(element, $"{key}[{i}]", shape with { Elements = null }), i);
                i++;
            }

            return array;
        }

        return TakeOne(value, key, shape);
    }

    private static object TakeOne(JsonElement value, string what, DatumShape shape)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            throw Error(ErrorCode.ValueNotConvertible, $"'{what}' is null; a PLC tag cannot hold that.");
        }

        object? converted;
        try
        {
            converted = Convert(value, shape) ?? throw Error(ErrorCode.ValueNotConvertible, $"'{what}' holds {Abridged(value)}, which does not fit a {shape.Text}.");
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException)
        {
            throw Error(ErrorCode.ValueNotConvertible, $"'{what}' holds {Abridged(value)}, which does not fit a {shape.Text}.", ex);
        }

        return shape.Type.Admits(converted) ? converted : throw PlcConvert.NotAdmitted($"'{what}'", converted, shape.Type);
    }

    private static string Abridged(JsonElement value) => ForeignText.Abridged(value.GetRawText());

    private static void WriteValue(Utf8JsonWriter writer, PacketValue value)
    {
        // An array of unsigned bytes that is no binary value is a byte[] too,
        // and a list of numbers like any other.
        if (value.Value is Array array && !value.Type.ArrayIsBinary)
        {
            writer.WriteStartArray();
            foreach (object? element in array)
            {
                WriteOne(writer, value with { Value = element });
            }

            writer.WriteEndArray();
            return;
        }

        WriteOne(writer, value);
    }

    private static void WriteOne(Utf8JsonWriter writer, PacketValue value)
    {
        switch (value.Value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case float number when float.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case float or double:
                throw Error(ErrorCode.ValueNotConvertible, $"'{value.Name}' is not a finite number, which JSON cannot hold.");
            case decimal exact:
                writer.WriteNumberValue(exact);
                break;
            case ulong whole:
                writer.WriteNumberValue(whole);
                break;
            case sbyte or byte or short or ushort or int or uint or long when value.Type.Form == ValueForm.TimeOfDay:
                writer.WriteStringValue(TimeSpan.FromMilliseconds(System.Convert.ToDouble(value.Value, CultureInfo.InvariantCulture)).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
                break;
            case sbyte or byte or short or ushort or int or uint or long:
                writer.WriteNumberValue(System.Convert.ToInt64(value.Value, CultureInfo.InvariantCulture));
                break;
            case char letter:
                writer.WriteStringValue(letter.ToString());
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case byte[] bytes:
                writer.WriteBase64StringValue(bytes);
                break;
            case DateTime moment when value.Type.Form == ValueForm.Date:
                writer.WriteStringValue(moment.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                break;
            case DateTime moment:
                writer.WriteStringValue(moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
                break;
            default:
                throw Error(ErrorCode.ValueNotConvertible, $"'{value.Name}' is a {value.Type}, which packets do not carry yet.");
        }
    }

    private static object? Convert(JsonElement value, DatumShape shape)
    {
        int? maxLength = shape.MaxLength;
        if (shape.Elements is { } elements)
        {
            return value.GetBytesFromBase64() is { } bytes && bytes.Length == elements ? bytes : null;
        }

        return shape.Type.Form switch
        {
            ValueForm.Bit => value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => Whole(value) is { } bit && (bit.IsZero || bit.IsOne) ? bit.IsOne : null,
                _ => null
            },
            ValueForm.Int8 => (sbyte?)Whole(value),
            ValueForm.UInt8 => (byte?)Whole(value),
            ValueForm.Int16 => (short?)Whole(value),
            ValueForm.UInt16 => (ushort?)Whole(value),
            ValueForm.Int32 or ValueForm.Duration => (int?)Whole(value),
            ValueForm.UInt32 => (uint?)Whole(value),
            ValueForm.Int64 => (long?)Whole(value),
            ValueForm.UInt64 => (ulong?)Whole(value),
            ValueForm.Single => Finite(value.GetSingle()),
            ValueForm.Double => Finite(value.GetDouble()),
            ValueForm.Decimal => value.GetDecimal(),
            ValueForm.Character => value.GetString() is { Length: 1 } letter ? letter[0] : null,
            ValueForm.Text => value.GetString() is { } text && (maxLength is null || text.Length <= maxLength) ? text : null,
            ValueForm.Date => Iso8601(value.GetString()!)?.Date,
            ValueForm.Moment => Iso8601(value.GetString()!),
            ValueForm.TimeOfDay => PlcConvert.TimeOfDay(TimeSpan.Parse(value.GetString()!, CultureInfo.InvariantCulture).Ticks / TimeSpan.TicksPerMillisecond),
            _ => null
        };
    }

    // A whole number however JSON writes it: a database may write a decimal as
    // 5.00 and a float as 5.000000000000000e+000, and the same value handed
    // back as an output parameter is taken. BigInteger reads every digit, so
    // a fraction is never rounded away; the double read first bounds the
    // exponent, or a few characters could ask for a number of any size.
    private static BigInteger? Whole(JsonElement value)
    {
        if (value.TryGetInt64(out long whole))
        {
            return whole;
        }

        return Math.Abs(value.GetDouble()) <= ulong.MaxValue
            && BigInteger.TryParse(value.GetRawText(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out BigInteger written)
                ? written
                : null;
    }

    // ISO 8601 and nothing else, in the shapes a database writes a moment in
    // JSON: a date, or a date and time to the second with up to seven
    // fractional digits, none included. A looser parse would read
    // "03/04/2026" as whichever day the culture says. A moment with an
    // offset from UTC is none of them: a PLC's moment has no offset, and
    // which one its clock keeps is the plant's to know, so the procedure
    // converts it rather than the engine guessing.
    private static readonly string[] IsoShapes =
    [
        "yyyy-MM-dd",
        "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
    ];

    private static DateTime? Iso8601(string text) =>
        DateTime.TryParseExact(text, IsoShapes, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime moment) ? moment : null;

    // A number beyond the type's range reads as infinity, which a PLC would
    // take for a real value; refused like any other value that does not fit.
    private static float? Finite(float number) => float.IsFinite(number) ? number : null;

    private static double? Finite(double number) => double.IsFinite(number) ? number : null;

    private static TransactionException Error(ErrorCode code, string detail, Exception? inner = null) =>
        new(new TransactionError(code, detail), inner);
}

// A packet a procedure returned: its text, handed on as it is to a later
// procedure, and its values indexed by key once, so that feeding thousands of
// tags from it costs one lookup each rather than a walk through the object.
// The values stay parts of root, which has to outlive them: one document for
// the whole packet, never one of its own for each.
// A key repeated in another case keeps its first value, as JSON readers do.
internal sealed class ReturnedPacket
{
    internal ReturnedPacket(string text, JsonElement root)
    {
        Text = text;
        Dictionary<string, JsonElement> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty property in root.EnumerateObject())
        {
            values.TryAdd(property.Name, property.Value);
        }

        Values = values;
    }

    public string Text { get; }

    internal IReadOnlyDictionary<string, JsonElement> Values { get; }
}

// One value going into a packet: the datum's name, its PLC type, and the
// value as the PLC delivered it.
public sealed record PacketValue(string Name, PlcType Type, object? Value);
