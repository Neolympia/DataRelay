using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using Xunit;

namespace DataRelay.Engine.Tests.Programs;

// The shape a procedure's output takes when it becomes a new datum.
public sealed class DataTypesTests
{
    // A binary output becomes an array of bytes as long as the size it
    // declares, and one of the longest array the station's protocol carries
    // when it declares none or more; of the size it declares, or of any,
    // while no protocol is known. Tried with bytes of 16, of 8, of no length
    // and of more than the test protocol carries, with it and without one.
    // Risk: a datum of bytes too short for what the procedure returns, or
    // longer than any tag can take.
    [Theory]
    [InlineData(16, TestProtocol.MaxArrayLength, 16)]
    [InlineData(8, TestProtocol.MaxArrayLength, 8)]
    [InlineData(null, TestProtocol.MaxArrayLength, TestProtocol.MaxArrayLength)]
    [InlineData(TestProtocol.MaxArrayLength + 1, TestProtocol.MaxArrayLength, TestProtocol.MaxArrayLength)]
    [InlineData(16, null, 16)]
    [InlineData(null, null, int.MaxValue)]
    public void BinaryOutput_BecomesAnArrayOfBytesOfItsSize(int? length, int? mostArrayElements, int elements)
    {
        var type = new TestParameterType(ValueFamily.Binary, length);

        DatumShape shape = DataTypes.OutputShape(type, "bytes", mostArrayElements);

        Assert.Equal(new DatumShape(new OutputType("bytes", type), null, elements), shape);
        Assert.True(shape.Type.ArrayIsBinary);
    }

    // A text output becomes a text as long as the size it declares, or of
    // any length when it declares none: no controller's length is laid on a
    // datum, only on the tag it goes to. Risk: a datum that cuts what the
    // procedure returns before any tag asked for less.
    [Theory]
    [InlineData(5)]
    [InlineData(null)]
    [InlineData(500)]
    public void TextOutput_BecomesATextOfItsSize(int? declared)
    {
        var type = new TestParameterType(ValueFamily.Text, declared);

        Assert.Equal(new DatumShape(new OutputType("text", type), declared), DataTypes.OutputShape(type, "text", TestProtocol.MaxArrayLength));
    }

    // A type written with thousands of blanks is named by its beginning, and
    // still read as the type it is. Risk: every message about the datum
    // carrying megabytes a saved text put there, until the memory ends.
    [Fact]
    public void AnOutputsName_IsNeverAsLongAsWhatWasWritten()
    {
        var type = new TestParameterType(ValueFamily.Text, 5);

        DatumShape shape = DataTypes.OutputShape(type, "text" + new string(' ', 100_000) + "(5)", TestProtocol.MaxArrayLength);

        Assert.InRange(shape.Text.Length, 1, 100);
        Assert.Equal(type, Assert.IsType<OutputType>(shape.Type).Parameter);
    }

    // Any other output takes the parameter's form, named as the station
    // writes the parameter's type, with no length: no controller picks a
    // type for it. Risk: a datum whose type a controller chose, with limits
    // the database's values do not have.
    [Theory]
    [InlineData(ValueFamily.Logical, ValueForm.Bit)]
    [InlineData(ValueFamily.WholeNumber, ValueForm.Int64)]
    [InlineData(ValueFamily.RealNumber, ValueForm.Double)]
    [InlineData(ValueFamily.Moment, ValueForm.Moment)]
    [InlineData(ValueFamily.TimeOfDay, ValueForm.TimeOfDay)]
    [InlineData(ValueFamily.MomentWithOffset, ValueForm.MomentWithOffset)]
    public void AnyOtherOutput_TakesTheParametersForm(ValueFamily family, ValueForm form)
    {
        var type = new TestParameterType(family, null);

        DatumShape shape = DataTypes.OutputShape(type, "value", TestProtocol.MaxArrayLength);

        Assert.Equal((form, "value", null, null), (shape.Type.Form, shape.Type.Name, shape.MaxLength, shape.Elements));
    }

    // A datum an output makes holds every value of its form, however a
    // controller's type would limit it: a moment of 1900 or a character
    // past ASCII stays as the database gave it, and only the tag or the
    // variable of a controller's type it goes to refuses it. Risk: a run
    // stopped for a value that never reaches the PLC.
    [Fact]
    public void AnOutputsDatum_HoldsWhatTheControllersTypeWouldRefuse()
    {
        DatumShape moment = DataTypes.OutputShape(new TestParameterType(ValueFamily.Moment, null), "datetime", TestProtocol.MaxArrayLength);
        DatumShape text = DataTypes.OutputShape(new TestParameterType(ValueFamily.Text, null), "nvarchar(max)", TestProtocol.MaxArrayLength);
        var old = new DateTime(1900, 1, 1);

        Assert.Equal(old, PlcConvert.ToPlc(old, moment, "x", intoTag: false));
        Assert.Equal("5 €", PlcConvert.ToPlc("5 €", text, "x", intoTag: false));
        DatumShape offset = DataTypes.OutputShape(new TestParameterType(ValueFamily.MomentWithOffset, null), "datetimeoffset", TestProtocol.MaxArrayLength);
        var abroad = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.FromHours(9));
        Assert.Equal(abroad, PlcConvert.ToPlc(abroad, offset, "x", intoTag: false));
        Assert.Equal(ErrorCode.ValueNotConvertible, Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(new DateTime(1999, 12, 31), TestTypes.Day, null, "x")).Error.Code);
        Assert.Equal(ErrorCode.ValueNotConvertible, Assert.Throws<TransactionException>(() => PlcConvert.ToPlc('é', TestTypes.Letter, null, "x")).Error.Code);
    }

    // Times go only where they mean the same: a date and a moment into each
    // other, a time of day only into a time of day, a duration only into a
    // whole number of the milliseconds it counts and back, a moment with an
    // offset from UTC only into another. Risk: a value accepted when the file
    // is read that the database refuses only when a run reaches it, or a
    // moment moved by an offset nobody chose.
    [Theory]
    [InlineData(ValueFamily.Moment, ValueFamily.Moment, true)]
    [InlineData(ValueFamily.TimeOfDay, ValueFamily.TimeOfDay, true)]
    [InlineData(ValueFamily.Duration, ValueFamily.WholeNumber, true)]
    [InlineData(ValueFamily.WholeNumber, ValueFamily.Duration, true)]
    [InlineData(ValueFamily.MomentWithOffset, ValueFamily.MomentWithOffset, true)]
    [InlineData(ValueFamily.Moment, ValueFamily.TimeOfDay, false)]
    [InlineData(ValueFamily.TimeOfDay, ValueFamily.Moment, false)]
    [InlineData(ValueFamily.Duration, ValueFamily.TimeOfDay, false)]
    [InlineData(ValueFamily.TimeOfDay, ValueFamily.Duration, false)]
    [InlineData(ValueFamily.Duration, ValueFamily.RealNumber, false)]
    [InlineData(ValueFamily.Logical, ValueFamily.Duration, false)]
    [InlineData(ValueFamily.Moment, ValueFamily.MomentWithOffset, false)]
    [InlineData(ValueFamily.MomentWithOffset, ValueFamily.Moment, false)]
    public void Times_GoOnlyWhereTheyMeanTheSame(ValueFamily from, ValueFamily to, bool fits)
    {
        Assert.Equal(fits, DataTypes.Fits(from, to));
    }
}
