using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DataRelay.Contracts;

// The one place that defines how a station file looks on disk, shared by the
// engine that reads it and the studio that writes it. Unknown properties are
// an error rather than noise: a misspelt key in a file that drives machinery
// should stop the load, not vanish quietly. An absent field is left out
// rather than written as null: a block holds exactly one kind, and a file
// showing "read": null beside "execute" reads as if it held two. A key
// written twice, in any case, is an error too: which of the two values counts
// would otherwise be the reader's guess, not the file's.
public static class StationConfigJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new OneNameEnumConverter() }
    };

    public static StationConfig? Deserialize(string json)
    {
        return JsonSerializer.Deserialize<StationConfig>(json, Options);
    }

    public static string Serialize(StationConfig config)
    {
        return JsonSerializer.Serialize(config, Options);
    }

    // A section of a piece as the file holds it, from the piece's own record
    // of it, written the way the rest of the file is.
    public static JsonElement Section<T>(T section)
    {
        return JsonSerializer.SerializeToElement(section, Options);
    }

    // A section read as the piece's own record of it, as strictly as the rest
    // of the file: a field it does not know, or a value of the wrong kind,
    // throws JsonException.
    public static T? ReadSection<T>(JsonElement section)
    {
        return section.Deserialize<T>(Options);
    }

    // The JSON Schema of a transaction written as blocks, generated from the
    // contracts themselves so it can never describe a format other than the
    // one the file holds. The editor's advanced view completes and checks
    // against it, and it is what to hand an AI asked to write a transaction.
    // A PLC type is the station's controller's: given its types, the schema
    // lists them wherever a tag or a variable names one; without, it says
    // only that one goes there.
    public static JsonNode TransactionSchema(IReadOnlyList<string>? plcTypes = null)
    {
        // The schema lists an enum's names only for the serializer's own
        // converter; what this one refuses beyond it, the schema need not say.
        var options = new JsonSerializerOptions(Options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        options.Converters.Clear();
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        var exporter = new JsonSchemaExporterOptions { TransformSchemaNode = (context, node) => PlcTypeNode(context, node, plcTypes) };
        JsonNode schema = JsonSchemaExporter.GetJsonSchemaAsNode(options, typeof(TransactionConfig), exporter);
        var root = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = "DataRelay transaction",
            ["description"] = "One transaction of a DataRelay station, as a stack of blocks: a start condition, steps run in order, and an optional end that answers the PLC. See docs/block-transactions.md."
        };
        foreach ((string key, JsonNode? value) in schema.AsObject().ToList())
        {
            schema.AsObject().Remove(key);
            root[key] = value;
        }

        return root;
    }

    private static JsonNode PlcTypeNode(JsonSchemaExporterContext context, JsonNode node, IReadOnlyList<string>? plcTypes)
    {
        if (context.PropertyInfo?.AttributeProvider?.IsDefined(typeof(PlcTypeNameAttribute), inherit: false) != true)
        {
            return node;
        }

        JsonObject type = plcTypes is null ? new JsonObject { ["type"] = "string" } : new JsonObject { ["enum"] = new JsonArray([.. plcTypes.Select(name => (JsonNode?)name)]) };
        type["description"] = "A PLC type of the controller the station names, written as that controller writes it.";
        return type;
    }
}
