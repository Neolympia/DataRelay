using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

// An execute block against the signature its procedure declares, with the
// types as SQL Server writes them. What the block names wrongly is an error,
// since the call would fail or send a value the procedure reads differently;
// what it leaves out is a warning, since the procedure may give that
// parameter a default.
public sealed class SignatureComparisonTests
{
    private static readonly IReadOnlyList<ProcedureParameter> Signature =
    [
        Declared("RecipeId", "int"),
        Declared("Label", "nvarchar(64)"),
        Declared("Batch", "uniqueidentifier", supported: false),
        Declared("Result", "decimal(10,2)", isOutput: true)
    ];

    // A block that names every parameter with the declared type and
    // direction has nothing to report; a false difference would block every
    // correct station from being applied.
    [Fact]
    public void BlockAsDeclared_HasNoFindings()
    {
        ExecuteStep step = Step([Input("RecipeId", "int"), Input("Label", "nvarchar(64)")], [Output("Result", "decimal(10,2)")]);

        Assert.Empty(new SignatureComparison(Without("Batch")).Compare(step));
    }

    // A parameter the procedure does not have is an error, for an input and
    // for an output alike: SQL Server refuses the call.
    [Fact]
    public void ParameterTheProcedureLacks_IsAnError()
    {
        ExecuteStep step = Step([Input("RecipeId", "int"), Input("Recipe", "int"), Input("Label", "nvarchar(64)")], [Output("Result", "decimal(10,2)"), Output("Extra", "int")]);

        Assert.Equal(
            [(SignatureMismatch.UnknownParameter, "Recipe", true), (SignatureMismatch.UnknownParameter, "Extra", true)],
            Summary(new SignatureComparison(Without("Batch")).Compare(step)));
    }

    public static TheoryData<string, string> WrongTypes => new()
    {
        { "RecipeId", "bigint" },
        { "Label", "nvarchar(32)" },
        { "Label", "varchar(64)" },
        { "Label", "nvarchar(max)" },
        { "RecipeId", "nvarchar(10)" },
    };

    // A type that differs in name, family, length or "max" is an error: the
    // server would convert the value silently, and a shorter length truncates
    // it.
    [Theory]
    [MemberData(nameof(WrongTypes))]
    public void TypeOtherThanDeclared_IsAnError(string parameter, string type)
    {
        List<ProcedureInput> inputs = [Input("RecipeId", "int"), Input("Label", "nvarchar(64)")];
        inputs[inputs.FindIndex(input => input.Parameter == parameter)] = Input(parameter, type);

        IReadOnlyList<SignatureFinding> findings = [.. new SignatureComparison(Without("Batch")).Compare(Step(inputs, [Output("Result", "decimal(10,2)")]))];

        Assert.Equal([(SignatureMismatch.TypeDiffers, parameter, true)], Summary(findings));
    }

    // A decimal's precision or scale is part of its type, so a different
    // one is an error like any other type: the procedure would round the
    // value it gets back.
    [Fact]
    public void DecimalOfOtherPrecisionOrScale_IsAnError()
    {
        ExecuteStep scale = Step([Input("RecipeId", "int"), Input("Label", "nvarchar(64)")], [Output("Result", "decimal(10,3)")]);
        ExecuteStep precision = Step([Input("RecipeId", "int"), Input("Label", "nvarchar(64)")], [Output("Result", "decimal(12,2)")]);

        Assert.Equal([(SignatureMismatch.TypeDiffers, "Result", true)], Summary(new SignatureComparison(Without("Batch")).Compare(scale)));
        Assert.Equal([(SignatureMismatch.TypeDiffers, "Result", true)], Summary(new SignatureComparison(Without("Batch")).Compare(precision)));
    }

    // A spelling SQL Server treats as the same type - numeric for decimal - is
    // the same type, so it is never reported as a difference.
    [Fact]
    public void SameTypeSpelledOtherwise_IsNoDifference()
    {
        ExecuteStep step = Step([Input("RecipeId", "int"), Input("Label", "nvarchar(64)")], [Output("Result", "numeric(10,2)")]);

        Assert.Empty(new SignatureComparison(Without("Batch")).Compare(step));
    }

    // The direction must be the declared one both ways: an output the
    // procedure does not declare OUTPUT fails the call, and an input on an
    // OUTPUT parameter drops the value the procedure hands back.
    [Fact]
    public void DirectionOtherThanDeclared_IsAnError_EitherWay()
    {
        ExecuteStep step = Step([Input("Label", "nvarchar(64)"), Input("Result", "decimal(10,2)")], [Output("RecipeId", "int")]);

        Assert.Equal(
            [(SignatureMismatch.DirectionDiffers, "Result", true), (SignatureMismatch.DirectionDiffers, "RecipeId", true)],
            Summary(new SignatureComparison(Without("Batch")).Compare(step)));
    }

    // A block naming a parameter whose type the engine cannot send is an
    // error that says so, never a type difference the person could not fix
    // by writing another type.
    [Fact]
    public void ParameterOfAnUnsupportedType_IsAnError()
    {
        ExecuteStep step = Step([Input("RecipeId", "int"), Input("Label", "nvarchar(64)"), Input("Batch", "nvarchar(36)")], [Output("Result", "decimal(10,2)")]);

        Assert.Equal([(SignatureMismatch.UnsupportedType, "Batch", true)], Summary(new SignatureComparison(Signature).Compare(step)));
    }

    // A declared parameter the block leaves out, of any type or direction,
    // is a warning and not an error: the catalog does not say whether a T-SQL
    // parameter has a default, and blocking would refuse a working call.
    [Fact]
    public void ParameterTheBlockLeavesOut_IsAWarning()
    {
        ExecuteStep step = Step([Input("RecipeId", "int")], []);

        Assert.Equal(
            [(SignatureMismatch.ParameterOmitted, "Label", false), (SignatureMismatch.ParameterOmitted, "Batch", false), (SignatureMismatch.ParameterOmitted, "Result", false)],
            Summary(new SignatureComparison(Signature).Compare(step)));
    }

    // Names match regardless of case, as the file's own check for repeated
    // parameters does: a name SQL Server accepts is not reported unknown.
    [Fact]
    public void NameInOtherCase_MatchesTheDeclaredParameter()
    {
        ExecuteStep step = Step([Input("recipeid", "int"), Input("LABEL", "nvarchar(64)")], [Output("result", "decimal(10,2)")]);

        Assert.Empty(new SignatureComparison(Without("Batch")).Compare(step));
    }

    // A signature holding two names that differ only in case, which only a
    // case-sensitive server could declare, is compared against the first of
    // them instead of failing, so one odd procedure never stops the check of
    // a whole station.
    [Fact]
    public void NamesDifferingOnlyInCase_AreComparedAgainstTheFirst()
    {
        IReadOnlyList<ProcedureParameter> signature = [Declared("Id", "int"), Declared("ID", "nvarchar(10)")];

        IReadOnlyList<SignatureFinding> findings = [.. new SignatureComparison(signature).Compare(Step([Input("id", "int")], []))];

        Assert.DoesNotContain(findings, finding => finding.IsError);
    }

    private static IReadOnlyList<ProcedureParameter> Without(string name) => [.. Signature.Where(parameter => parameter.Name != name)];

    private static IEnumerable<(SignatureMismatch, string, bool)> Summary(IEnumerable<SignatureFinding> findings) =>
        findings.Select(finding => (finding.Mismatch, finding.Parameter, finding.IsError));

    private static ProcedureParameter Declared(string name, string type, bool isOutput = false, bool supported = true) =>
        new(name, type, supported ? Parse(type) : null, isOutput);

    private static ExecuteStep Step(IReadOnlyList<ProcedureInput> inputs, IReadOnlyList<ProcedureOutput> outputs) =>
        new("dbo.Recipe", inputs, outputs, TimeSpan.FromSeconds(5));

    private static ProcedureInput Input(string parameter, string type) => new(parameter, "@" + parameter, Parse(type), new Constant(0));

    private static ProcedureOutput Output(string parameter, string type) => new(parameter, "@" + parameter, Parse(type), To: null);

    private static SqlType Parse(string text) => SqlType.TryParse(text, out SqlType? type) ? type : throw new ArgumentException(text);
}
