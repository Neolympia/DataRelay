using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed class StationIdTest
{
    // Any name a person gives a station becomes a file name safe on every
    // system the product installs on: accents lose their marks, other
    // characters become dashes, and a name with nothing usable left or a
    // Windows device name falls back to "station".
    [Theory]
    [InlineData("Linea 1", "linea-1")]
    [InlineData("Pressa già tarata", "pressa-gia-tarata")]
    [InlineData("  Forno / zona 2  ", "forno-zona-2")]
    [InlineData("MES_link", "mes_link")]
    [InlineData("CON", "station")]
    [InlineData("ライン", "station")]
    public void FromAName_ComesAFileNameSafeEverywhere(string name, string id)
    {
        string derived = StationId.From(name, []);

        Assert.Equal(id, derived);
        Assert.True(StationId.IsValid(derived));
    }

    // A new station never lands on an existing file: a file name already
    // taken, whatever its case, gets the next free number.
    [Fact]
    public void ATakenFileName_GetsANumber()
    {
        Assert.Equal("linea-1-3", StationId.From("Linea 1", ["linea-1", "LINEA-1-2"]));
    }

    // An id is valid from one character up to the maximum length, both
    // included: empty is not an id, one of exactly 100 characters is, and one
    // of 101 is not. Risk: a file name too long for some system the product
    // installs on accepted, or an id at the limit that was made by the
    // studio itself refused.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(StationId.MaxLength, true)]
    [InlineData(StationId.MaxLength + 1, false)]
    public void AnId_IsValidFromOneCharacterUpToTheMaximumLength(int length, bool valid)
    {
        Assert.Equal(valid, StationId.IsValid(new string('a', length)));
    }

    // An id ends where its last allowed character does: one with a line
    // break after it is not an id. Risk: a station file named with a line
    // break, made on Linux and refused with an error on Windows.
    [Fact]
    public void AnIdWithALineBreakAtTheEnd_IsNotValid()
    {
        Assert.False(StationId.IsValid("line1\n"));
    }

    // A derived id is cut to the maximum length less four, even for a very
    // long name, and so leaves room for the number that is added when it is
    // taken. Tried with 300 letters, which give 96 of them, and not the
    // fallback "station", which a stem left too long would become. Risk: a
    // long name giving an invalid id, a name's whole stem lost, or an id
    // that cannot be made unique.
    [Fact]
    public void AVeryLongName_StillLeavesRoomForTheNumber()
    {
        string stem = StationId.From(new string('a', 300), []);

        Assert.Equal(new string('a', StationId.MaxLength - 4), stem);
        Assert.True(StationId.IsValid(StationId.From(new string('a', 300), [stem])));
    }
}
