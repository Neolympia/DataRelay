using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// A stored procedure's signature for the editor to fill an execute block
// with, read with the credential the station's saved file names: the
// transaction editor never changes the credential, so the saved one is the
// one the block will run with, on the database its section names. The
// credential is resolved for each read and never kept.
public sealed class ProcedureSignatures(StationFolder folder, ISecretResolver secrets, PieceCatalog catalog, TimeSpan? wait = null)
{
    // How long the database has to answer before the editor stops waiting.
    public static readonly TimeSpan DatabaseWait = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _wait = wait ?? DatabaseWait;

    public async Task<SignatureAnswer> ReadAsync(string id, string? procedure, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(procedure))
        {
            return SignatureAnswer.Of(SignatureStatus.NoProcedureName);
        }

        string? text = StationId.IsValid(id) ? await folder.ReadAsync(id, ct) : null;
        if (text is null)
        {
            return SignatureAnswer.Of(SignatureStatus.NoStation);
        }

        DatabaseConfig? part = StationReader.Read(text)?.Database;
        DatabaseLink? database = DatabaseLinkParser.Parse(part, catalog, []);
        if (database is null)
        {
            return SignatureAnswer.Of(SignatureStatus.NoCredential, part?.Credential ?? string.Empty);
        }

        // Before the credential: setting one would not let the editor read
        // what the provider cannot tell.
        string provider = database.Provider.Title;
        if (database.Provider.Signatures is not { } reader)
        {
            return SignatureAnswer.Of(SignatureStatus.NotOffered, provider: provider);
        }

        if (!DatabaseCredential.TryConnectionOf(database, secrets, catalog, out Secret? connection, out ConfigurationError? problem))
        {
            SignatureStatus status = problem.Code switch
            {
                SecretCodes.SecretOtherProvider => SignatureStatus.OtherProvider,
                SecretCodes.SecretUnreadable => SignatureStatus.CredentialUnreadable,
                _ => SignatureStatus.NoCredential
            };
            return SignatureAnswer.Of(status, database.Credential);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_wait);
        SignatureLookup lookup;
        try
        {
            lookup = await reader.ReadAsync(connection, procedure.Trim(), limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return SignatureAnswer.Of(SignatureStatus.TimedOut, provider: provider);
        }

        return lookup switch
        {
            SignatureFound found => new SignatureAnswer(SignatureStatus.Found, found.Parameters),
            SignatureUnreachable unreachable => SignatureAnswer.Of(SignatureStatus.Unreachable, unreachable.Detail, provider),
            SignatureLoginRefused refused => SignatureAnswer.Of(SignatureStatus.LoginRefused, refused.Detail, provider),
            _ => SignatureAnswer.Of(SignatureStatus.NotFound)
        };
    }
}
