using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataRelay.Contracts;

// An enum read by its name alone. The serializer reads names joined by
// commas as their bits ORed together, so "Basic256Sha256, Aes128Sha256RsaOaep"
// would quietly be a third policy and "Int, Bool" a third type: a file asking
// for two values is refused instead. A number is refused too, since it would
// be read by its position in the list and mean something else the day the
// list changed order.
internal sealed class OneNameEnumConverter : JsonConverterFactory
{
    private static readonly JsonStringEnumConverter Names = new(namingPolicy: null, allowIntegerValues: false);

    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)typeof(OneNameEnumConverter).GetMethod(nameof(For), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeToConvert)
            .Invoke(null, [Names.CreateConverter(typeToConvert, options)])!;

    private static OneName<T> For<T>(JsonConverter names)
        where T : struct, Enum => new(names);

    private sealed class OneName<T>(JsonConverter names) : JsonConverter<T>
        where T : struct, Enum
    {
        private readonly JsonConverter<T> _names = (JsonConverter<T>)names;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString()!.Contains(',', StringComparison.Ordinal))
            {
                throw new JsonException("This value is one name, not a list of them.");
            }

            return _names.Read(ref reader, typeToConvert, options);
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => _names.Write(writer, value, options);
    }
}
