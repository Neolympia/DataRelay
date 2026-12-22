using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// Finding the length an S7 string declares from writes the PLC refuses. The
// PLC here answers as the bench's S7-1500 does: BadOutOfRange to a value
// longer than declared, BadIndexRangeNoData to one that fits, since the
// probe's index range lies past every character. The real PLC is tried in
// the engine's smoke tests.
public sealed class S7StringLengthTests
{
    private sealed class StandInPlc(int declared, Func<int, StatusCode?>? otherwise = null)
    {
        public List<int> Probes { get; } = [];

        public Task<StatusCode> ProbeAsync(int length, CancellationToken _)
        {
            Probes.Add(length);
            StatusCode answer = otherwise?.Invoke(length)
                ?? (length > declared ? StatusCodes.BadOutOfRange : StatusCodes.BadIndexRangeNoData);
            return Task.FromResult(answer);
        }
    }

    public static TheoryData<int, int, int> Declared => new()
    {
        { SiemensTypes.MaxStringLength, 30, 9 },
        { SiemensTypes.MaxWStringLength, 1, 15 },
        { SiemensTypes.MaxWStringLength, 40, 15 },
        { SiemensTypes.MaxWStringLength, SiemensTypes.MaxWStringLength - 1, 15 },
        { SiemensTypes.MaxWStringLength, SiemensTypes.MaxWStringLength, 15 }
    };

    // A length a STRING (to 254) or WSTRING (to 16382) declares is found
    // exactly, in at most 9 probes for a STRING and 15 for a WSTRING, the
    // first of them one character past the type's ceiling; tried with a
    // STRING[30] and WSTRINGs at both ends, one short of the ceiling and in
    // between. Risk: a length one off, which the PLC would refuse on every
    // run, or a search that keeps writing to a controller.
    [Theory]
    [MemberData(nameof(Declared))]
    public async Task Find_GivesTheDeclaredLengthInFewProbes(int ceiling, int declared, int most)
    {
        var plc = new StandInPlc(declared);

        PlcBrowse found = await S7StringLength.FindAsync(ceiling, plc.ProbeAsync, TestContext.Current.CancellationToken);

        Assert.Equal(new PlcStringLength(declared, plc.Probes.Count), found);
        Assert.InRange(plc.Probes.Count, 1, most);
        Assert.Equal(ceiling + 1, plc.Probes[0]);
    }

    // Every length from 0 to 254 is found, each in at most 9 probes. Risk: a
    // halving that misses some length the property above does not name.
    [Fact]
    public async Task Find_GivesEveryStringLength()
    {
        for (int declared = 0; declared <= SiemensTypes.MaxStringLength; declared++)
        {
            var plc = new StandInPlc(declared);

            PlcBrowse found = await S7StringLength.FindAsync(SiemensTypes.MaxStringLength, plc.ProbeAsync, TestContext.Current.CancellationToken);

            Assert.Equal(new PlcStringLength(declared, plc.Probes.Count), found);
            Assert.True(plc.Probes.Count <= 9, $"{declared} took {plc.Probes.Count} probes");
        }
    }

    // A PLC that takes a value longer than any string can be without
    // complaint does not check lengths: the search stops after that one
    // probe and says so, naming the length it tried (one past the ceiling),
    // rather than reporting the type's ceiling. Risk: every string of such a
    // PLC shown as 254 characters long, or a report that blames another
    // length.
    [Fact]
    public async Task Find_StopsWhenThePlcDoesNotCheckLengths()
    {
        var plc = new StandInPlc(30, _ => StatusCodes.BadIndexRangeNoData);

        PlcBrowse found = await S7StringLength.FindAsync(SiemensTypes.MaxStringLength, plc.ProbeAsync, TestContext.Current.CancellationToken);

        PlcLengthUnknown unknown = Assert.IsType<PlcLengthUnknown>(found);
        Assert.Equal(PlcLengthFailure.Unanswered, unknown.Failure);
        Assert.Equal([SiemensTypes.MaxStringLength + 1], plc.Probes);
        Assert.Contains("BadIndexRangeNoData", unknown.Detail, StringComparison.Ordinal);
        Assert.Contains($"to a value of {SiemensTypes.MaxStringLength + 1} characters", unknown.Detail, StringComparison.Ordinal);
    }

    // An answer that is neither of the two expected, at any probe, stops the
    // search there and names it; one that is not Bad (Good or Uncertain)
    // means the PLC wrote, and is told apart. Tried with Good and Uncertain
    // on the second probe, BadNotWritable and BadUserAccessDenied on the
    // third. Risk: probing on after a PLC wrote, or a length guessed from an
    // answer that does not tell it.
    [Theory]
    [InlineData(2, nameof(StatusCodes.Good), PlcLengthFailure.Written)]
    [InlineData(2, nameof(StatusCodes.UncertainLastUsableValue), PlcLengthFailure.Written)]
    [InlineData(3, nameof(StatusCodes.BadNotWritable), PlcLengthFailure.Unanswered)]
    [InlineData(3, nameof(StatusCodes.BadUserAccessDenied), PlcLengthFailure.Unanswered)]
    public async Task Find_StopsAtAnyOtherAnswer(int at, string answer, PlcLengthFailure failure)
    {
        int sent = 0;
        var status = (StatusCode)typeof(StatusCodes).GetField(answer)!.GetValue(null)!;
        var plc = new StandInPlc(30, _ => ++sent == at ? status : null);

        PlcBrowse found = await S7StringLength.FindAsync(SiemensTypes.MaxStringLength, plc.ProbeAsync, TestContext.Current.CancellationToken);

        PlcLengthUnknown unknown = Assert.IsType<PlcLengthUnknown>(found);
        Assert.Equal(failure, unknown.Failure);
        Assert.Equal(at, plc.Probes.Count);
        Assert.Equal(at, unknown.Probes);
        Assert.Contains(answer, unknown.Detail, StringComparison.Ordinal);
    }

    // The probe's index range lies past the last character of the longest
    // WSTRING, so it can never land on characters a variable holds. Risk: a
    // range inside the text, which the bench's S7-1500 writes for real.
    [Fact]
    public void ProbeRange_LiesPastEveryString()
    {
        Assert.Equal("16383", S7StringLength.ProbeRange);
    }
}
