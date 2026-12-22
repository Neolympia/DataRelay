using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Pieces;

// A piece's section read as the piece's own record.
public sealed class SectionReaderTests
{
    // A section that does not read as the piece's record is refused at its
    // path under the code of an unreadable section, and so is one that holds
    // no JSON at all, as code that builds a station leaves it unset. Tried
    // with an unknown field, a value of the wrong kind and no JSON. Risk: a
    // station whose section is unset stopping the reading with an exception
    // instead of the station's problems.
    [Fact]
    public void ASectionThatDoesNotRead_IsRefusedAtItsPath()
    {
        foreach (JsonElement section in new[] { Json("""{"name":"a","other":1}"""), Json("""{"name":1}"""), default })
        {
            List<ConfigurationError> errors = [];

            Assert.Null(SectionReader.Read<Sample>(section, "Plc.Sample", errors));
            ConfigurationError error = Assert.Single(errors);
            Assert.Equal(("Plc.Sample", FieldCodes.SectionUnreadable), (error.Path, error.Code));
        }

        Assert.Equal(new Sample("a"), SectionReader.Read<Sample>(Json("""{"name":"a"}"""), "Plc.Sample", []));
    }

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);

    private sealed record Sample(string Name);
}
