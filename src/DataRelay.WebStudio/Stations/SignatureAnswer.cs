using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Stations;

public enum SignatureStatus
{
    Found,
    NoProcedureName,
    NoStation,
    NoCredential,

    // The credential is kept but cannot be opened on this machine or by
    // this account: set again, not set for the first time.
    CredentialUnreadable,

    // The credential was set for another database provider than the
    // station's.
    OtherProvider,

    // The station's provider cannot tell a procedure's parameters.
    NotOffered,

    // No procedure by that name the station's login can see; whether it
    // exists cannot be told apart.
    NotFound,
    Unreachable,
    LoginRefused,
    TimedOut
}

// What reading a procedure's signature for the editor gave. Detail is the
// credential's name for NoCredential, CredentialUnreadable and
// OtherProvider, and the database driver's message for Unreachable and
// LoginRefused.
// Provider is the title of the station's provider, which the answers about
// its database name.
public sealed record SignatureAnswer(SignatureStatus Status, IReadOnlyList<ProcedureParameter> Parameters, string? Detail = null, string? Provider = null)
{
    public static SignatureAnswer Of(SignatureStatus status, string? detail = null, string? provider = null) => new(status, [], detail, provider);
}
