using System.ComponentModel;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Certificates;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Credentials;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// Who and what DataRelay trusts: the PLCs' certificates and its own, the
// credentials by name, the accounts. A connection string is set only on the
// page: it may hold a SQL password, and a tool's argument passes through
// the model's context and its provider, where a secret cannot be taken
// back. The changes say, as the line's do, whether they overwrite or remove
// and whether asking twice does more.
[McpServerToolType]
public static class AccessTools
{
    private const string Thumbprint = "The certificate's SHA-1 thumbprint, as list_plc_certificates gives it.";
    private const string CertificateReason = "Why, in at most 1000 characters, or nothing: the audit log keeps it with the change.";
    private const string CredentialName = "The credential's name, as list_credentials gives it.";

    [McpServerTool(Name = "list_plc_certificates", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The PLCs' certificates DataRelay's protocols have met, trusted or rejected, each with its fingerprints, subject and validity.")]
    [Authorize(Policy = nameof(Capability.ManageCertificates))]
    [Mirrors("GET", "/api/certificates")]
    public static Task<IReadOnlyList<PlcCertificate>> ListPlcCertificates(IPlcCertificates certificates, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return certificates.ListAsync(ct);
    }

    [McpServerTool(Name = "list_own_certificates", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("DataRelay's own certificates, for HTTPS and for each protocol that keeps some (protocol null for HTTPS), with the SHA-256 fingerprint a browser or a PLC's tools show.")]
    [Authorize(Policy = nameof(Capability.ManageCertificates))]
    [Mirrors("GET", "/api/certificates/own")]
    public static IReadOnlyList<OwnCertificateView> ListOwnCertificates(OwnCertificateList own)
    {
        ArgumentNullException.ThrowIfNull(own);
        return own.List();
    }

    [McpServerTool(Name = "list_credentials", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The credentials by name, each with whether it is set, the database provider it was set for, the server, database and login it connects with and the stations whose saved file names it, with the providers one can be set for; never a password.")]
    [Authorize(Policy = nameof(Capability.ManageCredentials))]
    [Mirrors("GET", "/api/credentials")]
    public static Task<CredentialList> ListCredentials(CredentialRegister register, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(register);
        return register.ListAsync(ct);
    }

    [McpServerTool(Name = "list_database_standings", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Whether the database of each kept credential answers, with the driver's message when it does not. A login the server turned away is not tried again until the credential changes or check_credential asks.")]
    [Authorize(Policy = nameof(Capability.ManageCredentials))]
    [Mirrors("GET", "/api/credentials/standings")]
    public static Task<IReadOnlyList<DatabaseStanding>> ListDatabaseStandings(DatabaseStandings standings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(standings);
        return standings.ListAsync(ct);
    }

    [McpServerTool(Name = "check_credential", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Connects now to the database of a kept credential and says whether it answers. With a wrong password each call counts towards locking the login on the server.")]
    [Authorize(Policy = nameof(Capability.ManageCredentials))]
    [Mirrors("POST", "/api/credentials/{name}/check")]
    public static async Task<CallToolResult> CheckCredential([Description(CredentialName)] string name, DatabaseStandings standings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(standings);
        return ToolReply.Of(await standings.CheckAsync(name, ct));
    }

    [McpServerTool(Name = "list_users", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The accounts: name, role and grants, whether a service, whether you may change it and, for a service, its keys by id and label; never a password or a key.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("GET", "/api/users")]
    public static IReadOnlyList<object> ListUsers(IHttpContextAccessor http, UserStore users, IAdministratorSlots slots) =>
        AccountViews.List(users, slots, ToolRequest.Actor(http).Name);

    [McpServerTool(Name = "trust_plc_certificate", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Trusts a PLC's rejected certificate, so DataRelay's sessions to that PLC are accepted. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.ManageCertificates))]
    [Mirrors("POST", "/api/certificates/{thumbprint}/trust")]
    public static async Task<CallToolResult> TrustPlcCertificate(
        [Description(Thumbprint)] string thumbprint,
        IHttpContextAccessor http,
        CertificateChanges certificates,
        [Description(CertificateReason)] string? reason = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return ToolReply.Of(await certificates.TrustAsync(thumbprint, reason, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "distrust_plc_certificate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Moves a PLC's trusted certificate back among the rejected: the sessions opened with it close, and DataRelay no longer connects to that PLC until it is trusted again. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.ManageCertificates))]
    [Mirrors("POST", "/api/certificates/{thumbprint}/distrust")]
    public static async Task<CallToolResult> DistrustPlcCertificate(
        [Description(Thumbprint)] string thumbprint,
        IHttpContextAccessor http,
        CertificateChanges certificates,
        [Description(CertificateReason)] string? reason = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return ToolReply.Of(await certificates.DistrustAsync(thumbprint, reason, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "discard_plc_certificate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a PLC's rejected certificate from the list; if the PLC presents it again, it comes back among the rejected. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.ManageCertificates))]
    [Mirrors("POST", "/api/certificates/{thumbprint}/discard")]
    public static async Task<CallToolResult> DiscardPlcCertificate(
        [Description(Thumbprint)] string thumbprint,
        IHttpContextAccessor http,
        CertificateChanges certificates,
        [Description(CertificateReason)] string? reason = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return ToolReply.Of(await certificates.DiscardAsync(thumbprint, reason, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "remove_credential", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a kept credential, which only the studio's page can set again; a station running with it keeps it until it is restarted. The answer is the list, as list_credentials gives it.")]
    [Authorize(Policy = nameof(Capability.ManageCredentials))]
    [Mirrors("DELETE", "/api/credentials/{name}")]
    public static async Task<CallToolResult> RemoveCredential(
        [Description(CredentialName)] string name,
        IHttpContextAccessor http,
        CredentialChanges credentials,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        return ToolReply.Of(await credentials.RemoveAsync(name, ToolRequest.Actor(http), ct));
    }
}
