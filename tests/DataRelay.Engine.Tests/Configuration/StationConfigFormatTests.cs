using System.Text.Json;
using DataRelay.Contracts;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

public sealed class StationConfigFormatTests
{
    // A station is written indented, in camelCase, its absent fields left out
    // and its enums by name. Written otherwise, every station would show as
    // changed against the copy in use, and an older file would not be read.
    [Fact]
    public void AStation_IsWrittenAsItAlwaysWas()
    {
        StationConfig station = StationConfigJson.Deserialize(TestStation.Json())!;

        string written = StationConfigJson.Serialize(station);

        Assert.Contains("\"is\": \"Equal\"", written, StringComparison.Ordinal);
        Assert.Contains("\n  \"transactions\": [", written, StringComparison.Ordinal);
        Assert.DoesNotContain("null", written, StringComparison.Ordinal);
        Assert.Equal(written, StationConfigJson.Serialize(StationConfigJson.Deserialize(written)!));
    }

    // A key written twice in a station file, whatever the case of each and
    // however deep, inside a piece's section too, makes the file unreadable.
    // Read as one of the two values, the station would run with a value its
    // author may not have meant, and nothing would tell which one counted.
    [Theory]
    [InlineData("""{ "name": "First", "name": "Last" }""")]
    [InlineData("""{ "name": "First", "NAME": "Last" }""")]
    [InlineData("""{ "transactions": [{ "name": "First", "Name": "Last" }] }""")]
    [InlineData("""{ "plc": { "opcUa": { "endpoint": "opc.tcp://a:4840", "endpoint": "opc.tcp://b:4840" } } }""")]
    public void AKeyWrittenTwice_IsRefused(string json)
    {
        Assert.Throws<JsonException>(() => StationConfigJson.Deserialize(json));
    }
}
