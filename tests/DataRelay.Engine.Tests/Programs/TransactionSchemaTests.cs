using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataRelay.Contracts;
using Xunit;

namespace DataRelay.Engine.Tests.Programs;

// The schema of a transaction is generated from the contracts, for the
// editor and for whoever writes a transaction by hand.
public sealed class TransactionSchemaTests
{
    // The schema spells every property of a transaction and every value of
    // its enumerations (operators, events, types) exactly as the station file
    // writes it, because integrators and AI tools write files against it; a
    // schema with other names would reject files the engine accepts. The
    // names come from the contracts themselves, walked from the transaction,
    // so a property or enum value added later is checked without a list to
    // update.
    [Fact]
    public void Schema_NamesEveryPropertyAndEnumValueAsTheFileWritesThem()
    {
        string schema = StationConfigJson.TransactionSchema().ToJsonString();
        HashSet<Type> seen = [];
        List<string> expected = [];
        Collect(typeof(TransactionConfig), seen, expected);

        Assert.Contains("steps", expected);
        Assert.Contains("GreaterOrEqual", expected);
        foreach (string name in expected)
        {
            Assert.Contains($"\"{name}\"", schema, StringComparison.Ordinal);
        }
    }

    // Given a controller's types, the schema lists them as the only values
    // wherever a tag, a variable or a reset names a PLC type, and nowhere
    // else: a procedure's parameter keeps its SQL type open. Without types,
    // no enum names any. Counted by the "type" of every object that also has
    // a "maxLength", the fields that hold a PLC type (ten: the two tags of a
    // start condition, a read's, a write's, a variable, a reset and the four
    // of the answer), against the parameters'.
    // Risk: an editor that offers the controller's types for an SQL type, or
    // leaves a tag's type without its list.
    [Fact]
    public void PlcTypes_AreListedWhereverAFieldHoldsOne_AndNowhereElse()
    {
        JsonNode schema = StationConfigJson.TransactionSchema(["A", "B"]);
        List<JsonNode?> plc = [];
        List<JsonNode?> other = [];
        Walk(schema, plc, other);

        Assert.Equal(10, plc.Count);
        Assert.All(plc, type => Assert.Equal("""["A","B"]""", type?["enum"]?.ToJsonString()));
        Assert.NotEmpty(other);
        Assert.All(other, type => Assert.Null(type?["enum"]));
        Assert.DoesNotContain("\"enum\":[\"A\"", StationConfigJson.TransactionSchema().ToJsonString(), StringComparison.Ordinal);
    }

    private static void Walk(JsonNode? node, List<JsonNode?> plc, List<JsonNode?> other)
    {
        if (node is JsonArray array)
        {
            foreach (JsonNode? item in array)
            {
                Walk(item, plc, other);
            }
        }
        else if (node is JsonObject json)
        {
            if (json["properties"] is JsonObject properties && properties.ContainsKey("type"))
            {
                (properties.ContainsKey("maxLength") ? plc : other).Add(properties["type"]);
            }

            foreach ((string _, JsonNode? child) in json)
            {
                Walk(child, plc, other);
            }
        }
    }

    private static void Collect(Type type, HashSet<Type> seen, List<string> names)
    {
        Type element = Nullable.GetUnderlyingType(type) ?? type;
        if (element.IsGenericType && element.GetGenericArguments() is [Type item])
        {
            element = item;
        }

        if (!element.Assembly.Equals(typeof(TransactionConfig).Assembly) || !seen.Add(element))
        {
            return;
        }

        if (element.IsEnum)
        {
            names.AddRange(Enum.GetNames(element));
            return;
        }

        foreach (PropertyInfo property in element.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name != "EqualityContract")
            {
                names.Add(JsonNamingPolicy.CamelCase.ConvertName(property.Name));
                Collect(property.PropertyType, seen, names);
            }
        }
    }
}
