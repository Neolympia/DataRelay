using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The editor's way to a procedure's signature: which credential it reads
// with, what it refuses before asking the database, and how long it waits.
// The database behind it is a stand-in; the real reader is tried against a
// real SQL Server in the engine's smoke tests.
public sealed class ProcedureSignaturesTest : IDisposable
{
    private static readonly ProcedureParameter Id = new("Id", "whole", TestParameterTypes.Read("whole"), IsOutput: false);

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-signature-").FullName;
    private readonly StationFolder _folder;

    public ProcedureSignaturesTest()
    {
        _folder = TestStationFolder.In(_directory);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // A procedure name that is missing or only spaces is refused before the
    // database is asked, tried with null, "" and "  ": asking for a blank
    // name would only turn the person's slip into a database round trip.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ABlankProcedureName_IsRefused_WithoutAskingTheDatabase(string? procedure)
    {
        await SaveAsync("line1", TestStation.Config());
        var reader = new StandInReader(new SignatureFound([Id]));

        SignatureAnswer answer = await Signatures(reader).ReadAsync("line1", procedure, Ct);

        Assert.Equal(SignatureStatus.NoProcedureName, answer.Status);
        Assert.Equal(0, reader.Calls);
    }

    // Only a station with a saved file has a credential to read with: an id
    // with no file, and one that cannot be a file name, are no station.
    // Reading with anything else would reach a database the station does not
    // name.
    [Theory]
    [InlineData("nowhere")]
    [InlineData("../line1")]
    public async Task AStationWithoutASavedFile_IsNoStation(string id)
    {
        await SaveAsync("line1", TestStation.Config());
        var reader = new StandInReader(new SignatureFound([Id]));

        SignatureAnswer answer = await Signatures(reader).ReadAsync(id, "dbo.Echo", Ct);

        Assert.Equal(SignatureStatus.NoStation, answer.Status);
        Assert.Equal(0, reader.Calls);
    }

    // A credential the file names but nobody set, and a file that names
    // none, are refused with the name the file gives, tried with "Elsewhere"
    // and "". The database is not asked: there is nothing to ask it with.
    [Theory]
    [InlineData("Elsewhere")]
    [InlineData("")]
    public async Task ACredentialThatIsNotSet_IsRefused_WithItsName(string credential)
    {
        await SaveAsync("line1", TestStation.Config().UsingCredential(credential));
        var reader = new StandInReader(new SignatureFound([Id]));

        SignatureAnswer answer = await Signatures(reader).ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Equal((SignatureStatus.NoCredential, credential), (answer.Status, answer.Detail));
        Assert.Equal(0, reader.Calls);
    }

    // A credential set for another provider than the station's is refused as
    // such, with its name, and the database is not asked. Its connection
    // string handed to this provider's reader would reach a server nobody
    // meant, and calling it not set would send whoever reads to set what is
    // already there.
    [Fact]
    public async Task ACredentialOfAnotherProvider_IsRefused_AsSuch()
    {
        await SaveAsync("line1", TestStation.Config());
        var reader = new StandInReader(new SignatureFound([Id]));

        SignatureAnswer answer = await new ProcedureSignatures(_folder, new OneSecret(TestStation.Credential, "Other"), TestCatalog.With(signatures: reader))
            .ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Equal((SignatureStatus.OtherProvider, TestStation.Credential), (answer.Status, answer.Detail));
        Assert.Equal(0, reader.Calls);
    }

    // A credential that is kept but cannot be opened on this machine or by
    // this account is refused as such, with its name, and the database is
    // not asked. Calling it not set would send whoever reads to set it for
    // the first time, looking for one that is already there.
    [Fact]
    public async Task ACredentialThatCannotBeRead_IsRefused_AsSuch()
    {
        await SaveAsync("line1", TestStation.Config());
        var reader = new StandInReader(new SignatureFound([Id]));

        SignatureAnswer answer = await new ProcedureSignatures(_folder, new UnreadableSecrets(), TestCatalog.With(signatures: reader))
            .ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Equal((SignatureStatus.CredentialUnreadable, TestStation.Credential), (answer.Status, answer.Detail));
        Assert.Equal(0, reader.Calls);
    }

    // A station whose provider cannot tell a procedure's parameters is
    // answered as such, naming the provider by its title, whatever its
    // credential: tried with one that is not set. Risk: an editor that fails
    // on a provider without signatures, blames the database, or sends the
    // person to set a credential that would not help.
    [Fact]
    public async Task AProviderOfferingNoSignatures_IsAnsweredAsSuch()
    {
        await SaveAsync("line1", TestStation.Config());

        SignatureAnswer answer = await new ProcedureSignatures(_folder, new OneSecret("Elsewhere"), TestCatalog.With())
            .ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Equal((SignatureStatus.NotOffered, TestCatalog.Provider.Title), (answer.Status, answer.Provider));
    }

    // The database's four answers come through as they are: the parameters
    // of a signature, a procedure the login cannot see, a server that could
    // not be reached and a login it refused, both with the driver's message
    // and the provider's title;
    // the name is asked for without the spaces around it, with the station's
    // own credential. Mixing them up would show a missing procedure as a
    // broken network, or a wrong password as a server down.
    [Fact]
    public async Task TheDatabasesAnswer_ComesThroughAsItIs()
    {
        await SaveAsync("line1", TestStation.Config());
        var found = new StandInReader(new SignatureFound([Id]));
        var missing = new StandInReader(new SignatureNotFound());
        var unreachable = new StandInReader(new SignatureUnreachable("No server at nowhere."));
        var refused = new StandInReader(new SignatureLoginRefused("Login failed for user 'line1'."));

        SignatureAnswer foundAnswer = await Signatures(found).ReadAsync("line1", "  dbo.Echo ", Ct);
        SignatureAnswer missingAnswer = await Signatures(missing).ReadAsync("line1", "dbo.Echo", Ct);
        SignatureAnswer unreachableAnswer = await Signatures(unreachable).ReadAsync("line1", "dbo.Echo", Ct);
        SignatureAnswer refusedAnswer = await Signatures(refused).ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Equal(SignatureStatus.Found, foundAnswer.Status);
        Assert.Equal([Id], foundAnswer.Parameters);
        Assert.Equal(("dbo.Echo", TestStation.Connection), (found.LastProcedure, found.LastConnection));
        Assert.Equal(SignatureStatus.NotFound, missingAnswer.Status);
        Assert.Equal((SignatureStatus.Unreachable, "No server at nowhere.", TestCatalog.Provider.Title), (unreachableAnswer.Status, unreachableAnswer.Detail, unreachableAnswer.Provider));
        Assert.Equal((SignatureStatus.LoginRefused, "Login failed for user 'line1'.", TestCatalog.Provider.Title), (refusedAnswer.Status, refusedAnswer.Detail, refusedAnswer.Provider));
    }

    // A database that does not answer within the wait is a wait that ran
    // out, not an error and not an endless page: tried with a wait of 300 ms
    // against a reader that never answers, which has to be over within the
    // test's own ten seconds.
    [Fact]
    public async Task ADatabaseThatDoesNotAnswer_TimesOut_AfterTheWait()
    {
        await SaveAsync("line1", TestStation.Config());

        Task<SignatureAnswer> reading = Signatures(new StandInReader(null as SignatureLookup), TimeSpan.FromMilliseconds(300)).ReadAsync("line1", "dbo.Echo", Ct);

        Assert.Same(reading, await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(10), Ct)));
        Assert.Equal(SignatureStatus.TimedOut, (await reading).Status);
    }

    // The caller going away - a closed page - is a cancellation, never a
    // database that did not answer in time.
    [Fact]
    public async Task TheCallerGoingAway_IsACancellation_NotATimeout()
    {
        await SaveAsync("line1", TestStation.Config());
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        gone.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Signatures(new StandInReader(null as SignatureLookup), TimeSpan.FromSeconds(30)).ReadAsync("line1", "dbo.Echo", gone.Token));
    }

    private ProcedureSignatures Signatures(IProcedureSignatureReader reader, TimeSpan? wait = null) =>
        new(_folder, new OneSecret(TestStation.Credential), TestCatalog.With(signatures: reader), wait);

    private Task SaveAsync(string id, StationConfig config) => _folder.WriteAsync(id, StationConfigJson.Serialize(config), Ct);

    // Every credential kept, none readable here, as one sealed under another
    // machine's key.
    private sealed class UnreadableSecrets : ISecretResolver
    {
        public Credential? Resolve(string name) => null;

        public SealedState StateOf(string name) => SealedState.Unreadable;
    }
}
