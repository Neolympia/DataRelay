using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

// The answer writes the error code into a tag whose CLR type has to match
// what the PLC declared, or the server rejects the write and the machine is
// left waiting.
public sealed class PlcValuesTests
{
    // The error code is handed over as the exact CLR type of the integer tag
    // the PLC declared, signed or unsigned, 32 or 64 bits. A value of another
    // type makes the server reject the write and the machine keeps waiting
    // for its answer.
    [Theory]
    [InlineData("Count", 20001)]
    [InlineData("Tally", 20001u)]
    [InlineData("Large", 20001L)]
    [InlineData("Huge", 20001ul)]
    public void ToIntegerTag_WidensTheCodeToWhateverThePlcDeclared(string typeName, object expected)
    {
        PlcType type = TestTypes.Named(typeName)!;

        Assert.Equal(expected, PlcValues.ToIntegerTag(20001, type));
    }

    // The validator already refuses a 16-bit ErrorCode, since it cannot hold
    // 50000; this is the second line of that defence.
    [Fact]
    public void ToIntegerTag_TooNarrowForTheCodes_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlcValues.ToIntegerTag(50001, TestTypes.Small));
    }
}
