using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Controllers.Siemens.Tests;

public sealed class SiemensControllerTests
{
    // Rule: the script the controller gives the page is page/page.js byte
    // for byte, the file its tests run. Risk: the page running another copy
    // than the one tested, or none, when the resource's name or path drifts.
    [Fact]
    public void ThePage_IsTheScriptItsTestsRun()
    {
        using Stream? page = SiemensController.Instance.OpenPage();
        Assert.NotNull(page);
        using var held = new MemoryStream();
        page.CopyTo(held);

        Assert.Equal(File.ReadAllBytes(Path.Combine(Repository.Root(), "src", "DataRelay.Controllers.Siemens", "page", "page.js")), held.ToArray());
    }

    // A STRING holds 254 characters and a WSTRING 16382, as an S7-1500 declares
    // them; no other type has a ceiling. Risk: a station that validates a text
    // tag the PLC cannot hold, and then fails on every read of it, or one that
    // refuses a tag the PLC has.
    [Theory]
    [InlineData("String", 254)]
    [InlineData("WString", 16382)]
    [InlineData("DInt", null)]
    public void LongestText_IsTheS7Ceiling(string typeName, int? max)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        Assert.Equal(max, type.LongestText);
    }

    // A CHAR and a STRING hold Latin-1 and a WCHAR and a WSTRING any
    // character; a DATE runs from 1990 to 2168, a DATE_AND_TIME from 1990 to
    // the end of 2089, a DTL from 1970 to the end of 2554, as an S7-1500
    // declares them. Risk: a value the PLC cannot hold reaching it, and a run
    // failing on the write, or a value it holds refused.
    [Theory]
    [MemberData(nameof(ValuesAgainstTypes))]
    public void AType_AdmitsOnlyWhatTheS7Holds(string typeName, object value, bool admitted)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        Assert.Equal(admitted, type.Admits(value));
    }

    public static TheoryData<string, object, bool> ValuesAgainstTypes() => new()
    {
        { "Char", 'ÿ', true },
        { "Char", '€', false },
        { "WChar", '€', true },
        { "String", "5 ÿ", true },
        { "String", "5 €", false },
        { "WString", "5 €", true },
        { "Date", new DateTime(1990, 1, 1), true },
        { "Date", new DateTime(1989, 12, 31), false },
        { "Date", new DateTime(2168, 12, 31), true },
        { "Date", new DateTime(2169, 1, 1), false },
        { "DateAndTime", new DateTime(1989, 12, 31, 23, 59, 59), false },
        { "DateAndTime", new DateTime(1990, 1, 1), true },
        { "DateAndTime", new DateTime(2089, 12, 31, 23, 59, 59), true },
        { "DateAndTime", new DateTime(2090, 1, 1), false },
        { "Dtl", new DateTime(1970, 1, 1), true },
        { "Dtl", new DateTime(1969, 12, 31, 23, 59, 59), false },
        { "Dtl", new DateTime(2554, 12, 31, 23, 59, 59), true },
        { "Dtl", new DateTime(2555, 1, 1), false },
    };

    // A type is read only as it is written, in its own case: one in another
    // case is refused under a code of its own that names it as written, and
    // a name the controller does not have under another; both codes are the
    // controller's. Risk: a file the server reads but the editor's schema
    // marks wrong, two files that differ only by a type's case, or a refusal
    // the page cannot explain.
    [Fact]
    public void AType_IsReadOnlyInItsOwnCase_AndAnyOtherIsRefusedUnderTheControllersCodes()
    {
        List<ConfigurationError> errors = [];

        Assert.Same(SiemensTypes.DInt, SiemensController.Instance.Types.Parse("DInt", "$.Type", errors));
        Assert.Empty(errors);
        Assert.Null(SiemensController.Instance.Types.Parse("DINT", "$.Type", errors));
        Assert.Null(SiemensController.Instance.Types.Parse("Integer", "$.Type", errors));

        Assert.Collection(
            errors,
            error => Assert.Equal((SiemensTypes.TypeCase, "DINT", "DInt"), (error.Code, error.Values!["text"], error.Values["type"])),
            error => Assert.Equal((SiemensTypes.TypeUnknown, "Integer"), (error.Code, error.Values!["text"])));
        Assert.Equal([SiemensTypes.TypeUnknown, SiemensTypes.TypeCase], SiemensController.Instance.Codes);
    }
}
