using DataRelay.Engine.Configuration;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

public sealed class StationFileTests
{
    // A key the format does not know - a typo, a word in another language -
    // is an error naming that key, never silently skipped, or a setting the
    // author believes in would simply not exist.
    [Fact]
    public void Parse_MisspelledProperty_IsRejectedNotIgnored()
    {
        StationParseResult result = StationFile.Parse("""{ "nome": "Line1" }""", TestCatalog.Instance);

        ConfigurationError error = Assert.Single(result.Errors);
        Assert.Contains("nome", error.Message, StringComparison.Ordinal);
    }

    // An enum written as a number is refused where it is written. Risk: a
    // number in place of a name changing meaning, unnoticed, the day the
    // list it indexes changed order.
    [Fact]
    public void Parse_AnEnumWrittenAsANumber_IsRejectedNotReadByPosition()
    {
        string json = TestStation.Json().Replace("\"is\": \"Equal\"", "\"is\": 0", StringComparison.Ordinal);

        StationParseResult result = StationFile.Parse(json, TestCatalog.Instance);

        ConfigurationError error = Assert.Single(result.Errors);
        Assert.Equal("$.transactions[0].start.compare.is", error.Path);
    }

    // An enum written as two names joined by a comma is refused where it is
    // written, as the serializer would otherwise read it as their bits ORed
    // together. Risk: a file asking for two values silently read as a third.
    [Fact]
    public void Parse_AnEnumWrittenAsTwoNames_IsRefusedNotCombined()
    {
        string json = TestStation.Json().Replace("\"is\": \"Equal\"", "\"is\": \"Equal, Greater\"", StringComparison.Ordinal);

        StationParseResult result = StationFile.Parse(json, TestCatalog.Instance);

        ConfigurationError error = Assert.Single(result.Errors);
        Assert.Equal(("$.transactions[0].start.compare.is", StationCodes.FileInvalidJson), (error.Path, error.Code));
    }

    // Text that is not valid JSON comes back as a failed result with one
    // error, not as an exception, with its code and the reader's detail among
    // its values for the page's sentence, so a half-written file is shown to
    // the person editing it, with what is wrong, instead of stopping the load.
    [Fact]
    public void Parse_MalformedJson_IsReported()
    {
        StationParseResult result = StationFile.Parse("""{ "name": "Line1", """, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        ConfigurationError error = Assert.Single(result.Errors);
        Assert.Equal(StationCodes.FileInvalidJson, error.Code);
        string detail = Assert.IsType<string>(error.Values!["detail"]);
        Assert.NotEmpty(detail);
        Assert.EndsWith(detail, error.Message, StringComparison.Ordinal);
    }
}
