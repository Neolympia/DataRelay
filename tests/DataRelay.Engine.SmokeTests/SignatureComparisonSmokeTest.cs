using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// An execute block checked against what a real SQL Server's catalog declares,
// as applying a station checks it: the reader's answer and the comparison
// together. A comparison that only met a stand-in could agree with itself
// while the real catalog said otherwise.
public sealed class SignatureComparisonSmokeTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly SqlParameterTypes Types = new();

    // A block naming dbo.DataRelay_Echo's parameters as declared, in the
    // file's spelling, finds nothing: the check must not stop a station
    // that is right.
    [Fact]
    public async Task ABlockAsDeclared_FindsNothing()
    {
        IReadOnlyList<ProcedureParameter> signature = await EchoSignatureAsync();

        ExecuteStep block = Block(
            [("Input", "int"), ("Label", "nvarchar(64)")],
            [("Doubled", "int"), ("LabelUpper", "nvarchar(64)")]);

        Assert.Empty(SignatureComparison.Compare(signature, block));
    }

    // A parameter the procedure lacks, a type other than the declared one
    // and an OUTPUT parameter passed as an input are each found, under the
    // parameter the block names: tried with @Missing, @Label as int and
    // @Doubled as an input.
    [Fact]
    public async Task ABlockNamingParametersWrongly_FindsEach()
    {
        IReadOnlyList<ProcedureParameter> signature = await EchoSignatureAsync();

        ExecuteStep block = Block(
            [("Input", "int"), ("Label", "int"), ("Doubled", "int"), ("Missing", "int")],
            [("LabelUpper", "nvarchar(64)")]);

        Assert.Equal(
            [("Label", SignatureMismatch.TypeDiffers), ("Doubled", SignatureMismatch.DirectionDiffers), ("Missing", SignatureMismatch.UnknownParameter)],
            SignatureComparison.Compare(signature, block).Select(finding => (finding.Parameter, finding.Mismatch)));
    }

    private async Task<IReadOnlyList<ProcedureParameter>> EchoSignatureAsync()
    {
        sql.SkipWhenAbsent();
        SignatureLookup lookup = await new ProcedureSignatureReader().ReadAsync(
            new Secret(sql.ConnectionString), SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);
        return Assert.IsType<SignatureFound>(lookup).Parameters;
    }

    private static ExecuteStep Block(IEnumerable<(string Name, string Type)> inputs, IEnumerable<(string Name, string Type)> outputs) =>
        new(
            SqlServerFixture.EchoProcedureName,
            [.. inputs.Select(input => new ProcedureInput(input.Name, "@" + input.Name, TypeOf(input.Type), new FromPacket(input.Name)))],
            [.. outputs.Select(output => new ProcedureOutput(output.Name, "@" + output.Name, TypeOf(output.Type), To: null))],
            TimeSpan.FromSeconds(5));

    private static ParameterType TypeOf(string written)
    {
        List<ConfigurationError> errors = [];
        ParameterType? type = Types.Parse(written, string.Empty, errors);
        Assert.Empty(errors);
        return type!;
    }
}
