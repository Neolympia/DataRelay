using System.Diagnostics;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The check a station's execute blocks go through as it is applied: what
// stops it, what only warns, and how long the database may take. The
// database is a stand-in; the real reader and the comparison are tried
// against a real SQL Server in the engine's smoke tests.
public sealed class SignatureCheckTest
{
    private const string Block = "Transactions[0].Steps[1].Execute";

    private static readonly Secret Connection = new("Server=nowhere;");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A procedure that declares exactly what the block names gives no error,
    // no warning and nothing unchecked: the check must not get in the way of
    // a station that is right.
    [Fact]
    public async Task AMatchingSignature_PassesClean()
    {
        SignatureCheckResult result = await Check(new StandInReader(new SignatureFound(TestStation.Signature))).CheckAsync(TestStation.Create(), Connection, Ct);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.Unchecked);
    }

    // Each way a block names a parameter wrongly is one error, under the
    // path of the entry it is about: the type under .Type (a different type,
    // and one the engine cannot pass), the direction under the entry itself
    // (an input the procedure declares OUTPUT, an output it does not), and a
    // name the procedure lacks under .Parameter. Tried on the block's input
    // In and on its output Out. An error off its field would leave the page
    // unable to show it beside what has to change.
    [Theory]
    [InlineData("In", "In", "text(10)", false, Block + ".Inputs[0].Type")]
    [InlineData("In", "In", "uniqueidentifier", false, Block + ".Inputs[0].Type")]
    [InlineData("In", "In", "whole", true, Block + ".Inputs[0]")]
    [InlineData("In", "Other", "whole", false, Block + ".Inputs[0].Parameter")]
    [InlineData("Out", "Out", "real", true, Block + ".Outputs[0].Type")]
    [InlineData("Out", "Out", "whole", false, Block + ".Outputs[0]")]
    public async Task EachParameterNamedWrongly_IsAnErrorUnderItsPath(string replaced, string name, string type, bool output, string path)
    {
        ProcedureParameter[] signature = [.. WithOutput.Select(parameter => parameter.Name == replaced ? TestStation.Parameter(name, type, output) : parameter)];

        SignatureCheckResult result = await Check(new StandInReader(new SignatureFound(signature))).CheckAsync(StationWithOutput(), Connection, Ct);

        Assert.Equal(path, Assert.Single(result.Errors).Path);
        Assert.Empty(result.Unchecked);
    }

    // What the check costs grows with the parameters a block names and not with
    // their square, and only the first problems are told, then that there are
    // more: tried with twenty thousand the procedure lacks. Risk: every
    // station's changes, which wait for one another, held for minutes by one
    // saved file, or an answer many times larger than the file.
    [Fact]
    public async Task ThousandsOfUnknownParameters_AreToldInMoments()
    {
        const int Many = 20_000;
        Station station = Parse(Rewritten(execute => execute with { Inputs = [.. Enumerable.Range(0, Many).Select(index => new ProcedureInputConfig($"P{index}", "whole", "In"))] }));
        long start = Stopwatch.GetTimestamp();

        SignatureCheckResult result = await Check(new StandInReader(new SignatureFound([]))).CheckAsync(station, Connection, Ct);

        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.Zero, TimeSpan.FromSeconds(10));
        Assert.Equal(ErrorList.Most + 1, result.Errors.Count);
        Assert.Equal($"{Block}.Inputs[{ErrorList.Most - 1}].Parameter", result.Errors[ErrorList.Most - 1].Path);
        Assert.Equal(FieldCodes.MoreProblems, result.Errors[^1].Code);
    }

    // The parameters that blocks leave out are told up to the same number,
    // however many blocks call the procedure and however many it declares,
    // and an error in the last block is still found. Tried with as many
    // blocks as ten transactions hold, on a procedure with as many parameters
    // as SQL Server allows. Risk: a small file that names one procedure in
    // thousands of blocks filling the memory with warnings, and every station
    // stopping with DataRelay.
    [Fact]
    public async Task ParametersLeftOutByEveryBlock_AreToldUpToANumber_AndTheErrorsStillFound()
    {
        const int Transactions = 10;
        const int Blocks = 63;
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        ExecuteStepConfig execute = transaction.Steps![1]!.Execute! with { TimeoutMs = 1 };
        StepConfig[] steps = [transaction.Steps[0]!, .. Enumerable.Repeat(new StepConfig(Execute: execute), Blocks)];
        TransactionConfig[] transactions = [.. Enumerable.Range(0, Transactions).Select(index => transaction with { Name = $"T{index}", Steps = steps })];
        transactions[^1] = transactions[^1] with { Steps = [.. steps[..^1], new StepConfig(Execute: execute with { Inputs = [new ProcedureInputConfig("Nowhere", "whole", "In")] })] };
        ProcedureParameter[] signature = [.. TestStation.Signature, .. Enumerable.Range(0, 2_100).Select(index => TestStation.Parameter($"P{index}", "whole", output: false))];

        long before = GC.GetAllocatedBytesForCurrentThread();
        SignatureCheckResult result = await Check(new StandInReader(new SignatureFound(signature))).CheckAsync(Parse(config with { Transactions = transactions }), Connection, Ct);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
        Assert.Equal(ErrorList.Most + 1, result.Warnings.Count);
        Assert.Equal($"Transactions[{Transactions - 1}].Steps[{Blocks}].Execute.Inputs[0].Parameter", Assert.Single(result.Errors).Path);
    }

    // A parameter the procedure declares and the block leaves out is only a
    // warning on the block, naming the parameter as the database writes it:
    // a database's catalog need not say whether a parameter has a default, so
    // refusing would block stations that run.
    [Fact]
    public async Task AParameterTheBlockLeavesOut_IsAWarningOnTheBlock()
    {
        ProcedureParameter[] signature = [.. TestStation.Signature, TestStation.Parameter("Shift", "whole", output: false)];

        SignatureCheckResult result = await Check(new StandInReader(new SignatureFound(signature))).CheckAsync(TestStation.Create(), Connection, Ct);

        Assert.Empty(result.Errors);
        ConfigurationError warning = Assert.Single(result.Warnings);
        Assert.Equal(Block, warning.Path);
        Assert.Contains("#Shift", warning.Message, StringComparison.Ordinal);
    }

    // A database that answers it has no such procedure for the login stops
    // the station, under the block's procedure name: every run would fail.
    [Fact]
    public async Task AProcedureTheLoginCannotSee_IsAnError()
    {
        SignatureCheckResult result = await Check(new StandInReader(new SignatureNotFound())).CheckAsync(TestStation.Create(), Connection, Ct);

        Assert.Equal(Block + ".ProcedureName", Assert.Single(result.Errors).Path);
        Assert.Empty(result.Unchecked);
    }

    // A database that cannot be reached is no signature, different or not:
    // a warning on the block naming the provider by its title, and the
    // procedure named as unchecked, so a server down for maintenance does
    // not keep a station from being applied.
    [Fact]
    public async Task AnUnreachableDatabase_LeavesTheProcedureUnchecked_WithAWarning()
    {
        SignatureCheckResult result = await Check(new StandInReader(new SignatureUnreachable("Connection refused."))).CheckAsync(TestStation.Create(), Connection, Ct);

        Assert.Empty(result.Errors);
        ConfigurationError warning = Assert.Single(result.Warnings);
        Assert.Equal((Block + ".ProcedureName", TestCatalog.Provider.Title), (warning.Path, warning.Values!["provider"]));
        Assert.Equal([TestStation.Procedure], result.Unchecked);
    }

    // A provider that cannot tell a procedure's parameters leaves every
    // procedure the station calls unchecked, in the order it first calls
    // them, with no error and no warning at each block, and says it offered
    // none. Risk: a station on such a provider refused, or recorded as
    // checked.
    [Fact]
    public async Task AProviderOfferingNoSignatures_LeavesEveryProcedureUnchecked()
    {
        SignatureCheckResult result = await new SignatureCheck().CheckAsync(StationCalling(TestStation.Procedure, "dbo.Other"), Connection, Ct);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Equal([TestStation.Procedure, "dbo.Other"], result.Unchecked);
        Assert.False(result.Offered);
    }

    // A login the server refused is no signature either, and is said to be
    // a refused login rather than a server out of reach: a warning with its
    // own code on the block, and the procedure named as unchecked, so a
    // password set after applying does not keep a station from being
    // applied. Risk: an integrator who waits for a network that works while
    // the password is wrong.
    [Fact]
    public async Task ARefusedLogin_LeavesTheProcedureUnchecked_WithAWarningOfItsOwn()
    {
        SignatureCheckResult result = await Check(new StandInReader(new SignatureLoginRefused("Login failed for user 'line1'."))).CheckAsync(TestStation.Create(), Connection, Ct);

        Assert.Empty(result.Errors);
        ConfigurationError warning = Assert.Single(result.Warnings);
        Assert.Equal((Block + ".ProcedureName", StationErrorCodes.SignatureLoginRefused), (warning.Path, warning.Code));
        Assert.Equal([TestStation.Procedure], result.Unchecked);
    }

    // The wait covers the whole station: a database that never answers
    // leaves the procedure it hangs on and every one after it unchecked,
    // and the later ones are not even asked. Tried with two procedures and
    // a wait of 200 ms; a wait per procedure would let applying hang for as
    // many waits as the station has procedures.
    [Fact]
    public async Task ADatabaseThatNeverAnswers_LeavesTheRestUnchecked_WithinOneWait()
    {
        var reader = new StandInReader(new Dictionary<string, SignatureLookup?> { [TestStation.Procedure] = null, ["dbo.Other"] = new SignatureNotFound() });

        SignatureCheckResult result = await Check(reader, TimeSpan.FromMilliseconds(200)).CheckAsync(StationCalling(TestStation.Procedure, "dbo.Other"), Connection, Ct);

        Assert.Empty(result.Errors);
        Assert.Equal([TestStation.Procedure, "dbo.Other"], result.Unchecked);
        Assert.Equal([TestStation.Procedure], reader.Procedures);
        Assert.Equal(2, result.Warnings.Count);
    }

    // A procedure several blocks call is read once and every block is
    // checked against it: tried with two blocks calling dbo.Echo with the
    // wrong type, which gives one error under each. Reading it per block
    // would spend the one wait on the same question.
    [Fact]
    public async Task AProcedureCalledTwice_IsReadOnce_AndBothBlocksAreChecked()
    {
        var reader = new StandInReader(new SignatureFound([TestStation.Parameter("In", "real", output: false)]));

        SignatureCheckResult result = await Check(reader).CheckAsync(StationCalling(TestStation.Procedure, TestStation.Procedure), Connection, Ct);

        Assert.Equal(1, reader.Calls);
        Assert.Equal([Block + ".Inputs[0].Type", "Transactions[0].Steps[2].Execute.Inputs[0].Type"], result.Errors.Select(error => error.Path));
    }

    // The caller going away is a cancellation, never a database that did
    // not answer: a request abandoned halfway must not apply a station with
    // its procedures marked unchecked. Tried with a caller gone while the
    // database is being asked, and with one gone before the check begins.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCallerGoingAway_IsACancellation(bool goneBefore)
    {
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        if (goneBefore)
        {
            await gone.CancelAsync();
        }
        else
        {
            gone.CancelAfter(TimeSpan.FromMilliseconds(100));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Check(new StandInReader(null as SignatureLookup), TimeSpan.FromSeconds(30)).CheckAsync(TestStation.Create(), Connection, gone.Token));
    }

    private static readonly ProcedureParameter[] WithOutput = [.. TestStation.Signature, TestStation.Parameter("Out", "whole", output: true)];

    private static Checking Check(IProcedureSignatureReader reader, TimeSpan? wait = null) => new(reader, wait);

    // The check of a station whose database is asked through the reader.
    private sealed record Checking(IProcedureSignatureReader Reader, TimeSpan? Wait)
    {
        public Task<SignatureCheckResult> CheckAsync(Station station, Secret connection, CancellationToken ct) =>
            new SignatureCheck(Wait).CheckAsync(station.Asking(Reader), connection, ct);
    }

    // The test station with an output beside its input.
    private static Station StationWithOutput() =>
        Parse(Rewritten(execute => execute with { Outputs = [new ProcedureOutputConfig("Out", "whole")] }));

    // The test station with one execute block per procedure named, each
    // passing the datum In as the station's own block does.
    private static Station StationCalling(params string[] procedures)
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        StepConfig read = transaction.Steps![0]!;
        ExecuteStepConfig execute = transaction.Steps[1]!.Execute!;
        StepConfig[] steps = [read, .. procedures.Select(procedure => new StepConfig(Execute: execute with { ProcedureName = procedure }))];
        return Parse(config with { Transactions = [transaction with { Steps = steps }] });
    }

    private static StationConfig Rewritten(Func<ExecuteStepConfig, ExecuteStepConfig> change)
    {
        StationConfig config = TestStation.Config();
        TransactionConfig transaction = config.Transactions![0]!;
        StepConfig[] steps = [transaction.Steps![0]!, new StepConfig(Execute: change(transaction.Steps[1]!.Execute!))];
        return config with { Transactions = [transaction with { Steps = steps }] };
    }

    private static Station Parse(StationConfig config)
    {
        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        return result.Station;
    }
}
