using System.Net;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Reading a procedure's signature over HTTP, and checking the procedures as a
// station is applied, through the real studio and the test provider, whose
// signatures a stand-in gives: who may, and what each answer looks like to
// the page. What a real database's catalog answers is tried in the engine's
// smoke tests (ProcedureSignatureReaderTest, SignatureComparisonSmokeTest).
public sealed class SignatureApiTest : IAsyncLifetime
{
    private const string Credential = "SignatureDb";

    private const string Fill = "dbo.Fill";

    private const string Missing = "dbo.Missing";

    private const string Down = "dbo.Down";

    private static readonly StandInReader Reader = new(new Dictionary<string, SignatureLookup?>
    {
        [TestStation.Procedure] = new SignatureFound(TestStation.Signature),
        [Fill] = new SignatureFound(
        [
            TestStation.Parameter("Id", "whole", output: false),
            TestStation.Parameter("Code", "text(20)", output: false),
            TestStation.Parameter("Key", "guid", output: false),
            TestStation.Parameter("Result", "real", output: true)
        ]),
        [Missing] = new SignatureNotFound(),
        [Down] = new SignatureUnreachable("no server listens there")
    });

    private StudioHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync(async stations =>
        {
            await File.WriteAllTextAsync(Path.Combine(stations, "line1.json"), StationConfigJson.Serialize(TestStation.Config().UsingCredential(Credential)), Ct);
            await File.WriteAllTextAsync(Path.Combine(stations, "line2.json"), StationConfigJson.Serialize(TestStation.Config("Linea2").UsingCredential("NobodySetThis")), Ct);
            await File.WriteAllTextAsync(Path.Combine(stations, "line3.json"), StationConfigJson.Serialize(Misnamed(TestStation.Config("Linea3").UsingCredential(Credential))), Ct);
        }, catalog: TestCatalog.With(signatures: Reader));
        _host.Service<SealedSecrets>().Save(Credential, TestCredential.Of(TestStation.Connection));
    }

    public async ValueTask DisposeAsync() => await _host.DisposeAsync();

    // Reading a signature takes the right to edit, not only to look: it is
    // there to fill a block, and it reaches the database with the station's
    // credential. An observer is refused.
    [Fact]
    public async Task AnObserver_CannotReadASignature()
    {
        HttpClient observer = await _host.SignedInAsync("olga", StudioHost.AdminPassword, Role.Observer);

        HttpResponseMessage response = await observer.GetAsync(SignaturePath("line1", TestStation.Procedure), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // A credential the station names but nobody set is a 422 that carries
    // its name for the page to show, so the person knows which credential to
    // set rather than suspecting the database.
    [Fact]
    public async Task ACredentialThatIsNotSet_IsRefused_WithItsName()
    {
        JsonElement refusal = await RefusalAsync("line2", TestStation.Procedure, HttpStatusCode.UnprocessableEntity);

        Assert.Equal("signature.noCredential", refusal.GetProperty("code").GetString());
        Assert.Equal("NobodySetThis", refusal.GetProperty("values").GetProperty("name").GetString());
    }

    // A database that cannot be reached is a 502 with its own code, never a
    // procedure that is not there.
    [Fact]
    public async Task ADatabaseThatCannotBeReached_IsAnUnreachableDatabase()
    {
        JsonElement refusal = await RefusalAsync("line1", Down, HttpStatusCode.BadGateway);

        Assert.Equal("signature.unreachable", refusal.GetProperty("code").GetString());
    }

    // A procedure's parameters come back in the order the database gives
    // them, each with its type as the database writes it, whether the
    // provider can pass that type, and whether it is OUTPUT. A type dropped
    // instead of named would leave the page unable to say why a parameter
    // cannot be filled.
    [Fact]
    public async Task AProcedure_ComesBackAsItsParameters()
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage response = await integrator.GetAsync(SignaturePath("line1", Fill), Ct);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ["Id whole True False", "Code text(20) True False", "Key guid False False", "Result real True True"],
            body.GetProperty("parameters").EnumerateArray().Select(parameter =>
                $"{parameter.GetProperty("name")} {parameter.GetProperty("type")} {parameter.GetProperty("supported")} {parameter.GetProperty("output")}"));
    }

    // A procedure the login cannot see is a 404 that names the procedure as
    // asked.
    [Fact]
    public async Task AProcedureThatIsNotThere_IsNotFound()
    {
        JsonElement refusal = await RefusalAsync("line1", Missing, HttpStatusCode.NotFound);

        Assert.Equal("signature.notFound", refusal.GetProperty("code").GetString());
        Assert.Equal(Missing, refusal.GetProperty("values").GetProperty("procedure").GetString());
    }

    // Applying checks every procedure against what the database declares: a
    // station whose block names dbo.Echo as declared is applied with no
    // warning, and one whose block passes a parameter dbo.Echo lacks is a 422
    // with the error under that parameter, for the page to show beside it.
    [Fact]
    public async Task Applying_ChecksTheProcedures_AgainstTheDatabase()
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage right = await StudioHost.PostAsync(integrator, "/api/stations/line1/apply", new { reason = "Commissioning", stamp = await _host.StampOfAsync("line1") });
        HttpResponseMessage wrong = await StudioHost.PostAsync(integrator, "/api/stations/line3/apply", new { reason = "Commissioning", stamp = await _host.StampOfAsync("line3") });
        JsonElement applied = await right.Content.ReadFromJsonAsync<JsonElement>(Ct);
        JsonElement refused = await wrong.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(0, applied.GetProperty("warnings").GetArrayLength());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal("Transactions[0].Steps[1].Execute.Inputs[0].Parameter", refused.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    // The test station with its block passing In under the name Missing.
    private static StationConfig Misnamed(StationConfig config)
    {
        TransactionConfig transaction = config.Transactions![0]!;
        ExecuteStepConfig execute = transaction.Steps![1]!.Execute!;
        StepConfig misnamed = new(Execute: execute with { Inputs = [execute.Inputs![0]! with { Parameter = "Missing" }] });
        return config with { Transactions = [transaction with { Steps = [transaction.Steps[0]!, misnamed] }] };
    }

    private static string SignaturePath(string station, string procedure) => $"/api/stations/{station}/signature?procedure={Uri.EscapeDataString(procedure)}";

    private async Task<JsonElement> RefusalAsync(string station, string procedure, HttpStatusCode expected)
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);
        HttpResponseMessage response = await integrator.GetAsync(SignaturePath(station, procedure), Ct);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
