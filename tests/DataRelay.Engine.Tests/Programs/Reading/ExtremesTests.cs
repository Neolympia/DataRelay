using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Reading;

// Whether a datum may hold a value a procedure parameter does not, asked of
// the test controller's and the test provider's types.
public sealed class ExtremesTests
{
    // A datum may not fit a parameter only when some value of its type is
    // one the parameter does not hold, as the provider's parameter answers
    // for each end of the datum: a tag into a parameter that holds its whole
    // range never warns, nor does an output into a parameter of its own
    // type, while a tag or an output wider than the parameter, a longer text
    // or more bytes do; a "small" holds 32767 either way, so a 16-bit tag,
    // whose lowest is -32768, does not fit it. Risk: a warning on every
    // well-made station, which teaches to ignore it, or none where a run
    // will stop.
    [Theory]
    [MemberData(nameof(DatumsAgainstParameters))]
    public void ADatum_MayNotFit_OnlyWhenSomeOfItsValuesDoNot(DatumShape datum, string written, bool mayNotFit)
    {
        ParameterType parameter = TestParameterTypes.Read(written)!;

        Assert.Equal(mayNotFit, Extremes.MayNotFit(parameter, datum));
    }

    public static TheoryData<DatumShape, string, bool> DatumsAgainstParameters() => new()
    {
        { Tag(TestTypes.Flag), "flag", false },
        { Tag(TestTypes.Tiny), "small", false },
        { Tag(TestTypes.Small), "small", true },
        { Tag(TestTypes.Count), "whole", false },
        { Tag(TestTypes.Count), "small", true },
        { Tag(TestTypes.Huge), "whole", false },
        { Tag(TestTypes.Measure), "real", false },
        { Tag(TestTypes.Letter), "text(1)", false },
        { Tag(TestTypes.Day), "moment", false },
        { Tag(TestTypes.Stamp), "moment", false },
        { Tag(TestTypes.Clock), "time", false },
        { Tag(TestTypes.Span), "whole", false },
        { Tag(TestTypes.Span), "small", true },
        { new DatumShape(TestTypes.Note, 20), "text(20)", false },
        { new DatumShape(TestTypes.Note, 20), "text(10)", true },
        { new DatumShape(TestTypes.Octet, null, 16), "bytes(16)", false },
        { new DatumShape(TestTypes.Octet, null, 16), "bytes(8)", true },
        { Output("small"), "small", false },
        { Output("small"), "whole", false },
        { Output("whole"), "small", true },
        { Output("moment"), "moment", false },
        { Output("text(20)"), "text", false },
        { Output("text"), "text", false },
        { Output("text"), "text(50)", true },
        { Output("bytes"), "bytes(10)", true },
    };

    // An array written with a length below zero, which a draft may name while
    // its protocol is not known, is weighed as an empty one and never throws,
    // however far below. Risk: a saved draft is parsed at every start and for
    // everybody's list of the stations, so one that throws stops both.
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void AnArrayBelowZero_IsWeighedAsAnEmptyOne(int elements) =>
        Assert.False(Extremes.MayNotFit(TestParameterTypes.Read("bytes(8)")!, new DatumShape(TestTypes.Octet, null, elements)));

    private static DatumShape Tag(PlcType type) => new(type, null);

    // An output of the test provider's type, in a station whose protocol is
    // not known: bytes of any size.
    private static DatumShape Output(string written) =>
        DataTypes.OutputShape(TestParameterTypes.Read(written)!, written, mostArrayElements: null);
}
