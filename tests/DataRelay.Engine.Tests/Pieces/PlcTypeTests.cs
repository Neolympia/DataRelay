using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.Tests.Pieces;

// What the engine makes of a controller's type from the form it declares.
public sealed class PlcTypeTests
{
    // Every form a controller may declare has a family and a CLR type to be
    // held in, each chosen for it: none falls to a default. Risk: a form
    // added to the enum and taken in silence for a whole number or a moment,
    // fitting where its values do not go.
    [Fact]
    public void EveryForm_HasAFamilyAndATypeToBeHeldIn()
    {
        foreach (ValueForm form in Enum.GetValues<ValueForm>())
        {
            var type = new AnyType(form);
            Assert.True(Enum.IsDefined(type.Family), form.ToString());
            Assert.NotNull(type.HeldIn);
        }
    }

    // A type admits a character or a text up to its last character, that
    // one included, and a date or a moment from its earliest to its latest,
    // both included; every other value it admits as it is. Tried at each
    // bound and one past it. Risk: the last character a PLC holds, or the
    // first or last day of its range, refused as a value it cannot hold.
    [Fact]
    public void AType_AdmitsUpToItsBoundsIncluded()
    {
        Assert.True(TestTypes.Letter.Admits('\x7F'));
        Assert.False(TestTypes.Letter.Admits('\x80'));
        Assert.True(TestTypes.Note.Admits("a\x7F"));
        Assert.False(TestTypes.Note.Admits("a\x80"));
        Assert.True(TestTypes.Day.Admits(TestTypes.Day.Earliest));
        Assert.True(TestTypes.Day.Admits(TestTypes.Day.Latest));
        Assert.False(TestTypes.Day.Admits(TestTypes.Day.Earliest.AddTicks(-1)));
        Assert.False(TestTypes.Day.Admits(TestTypes.Day.Latest.AddTicks(1)));
        Assert.True(TestTypes.Count.Admits(int.MaxValue));
    }

    private sealed record AnyType(ValueForm FormDeclared) : PlcType("Any", FormDeclared);
}
