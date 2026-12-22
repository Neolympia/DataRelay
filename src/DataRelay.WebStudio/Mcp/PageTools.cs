using System.ComponentModel;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Extensions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The changes that take a password, a connection string or a file are made
// by a person on the page: a tool's arguments and answers pass through the
// model's context and its provider, where a secret cannot be taken back. The
// tool answers with a link to the page's section instead (MCP's URL
// elicitation), so the AI can bring the person there. The person signs in
// with their own account and acts with their own role, and the audit log
// records them, not the key. The link is the address the client's request
// reached, as the studio received it, and carries nothing else: behind a
// proxy that rewrites the host, it is the address the proxy called. Each
// tool says it does not only read, as its route, so a client asks the
// person before giving the link.
[McpServerToolType]
public static class PageTools
{
    private const string Snapshots = "backup";

    [McpServerTool(Name = "export_key_copy", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A key copy (the data key under a password) is made by a person on the page, since its password must not pass through an AI: the answer is a link to that page, to give to the person.")]
    [Authorize(Policy = nameof(Capability.ManageKeyCopy))]
    [Mirrors("POST", "/api/key-copy/export")]
    public static CallToolResult ExportKeyCopy(IHttpContextAccessor http) =>
        OnThePage(http, Snapshots, "Make the key copy on the page, under a password of your own.");

    [McpServerTool(Name = "export_snapshot", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A snapshot (the data folder as one file) is made by a person on the page, since the file and its password must not pass through an AI: the answer is a link to that page, to give to the person.")]
    [Authorize(Policy = nameof(Capability.TakeSnapshots))]
    [Mirrors("POST", "/api/snapshot/export")]
    public static CallToolResult ExportSnapshot(IHttpContextAccessor http) =>
        OnThePage(http, Snapshots, "Make the snapshot on the page.");

    [McpServerTool(Name = "import_snapshot", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A snapshot to restore at the next start is brought by a person on the page, since the file and its password must not pass through an AI: the answer is a link to that page, to give to the person. cancel_snapshot_restore discards one already brought.")]
    [Authorize(Policy = nameof(Capability.RestoreSnapshots))]
    [Mirrors("POST", "/api/snapshot/import")]
    public static CallToolResult ImportSnapshot(IHttpContextAccessor http) =>
        OnThePage(http, Snapshots, "Bring the snapshot to restore on the page.");

    [McpServerTool(Name = "turn_on_key_passwords", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Putting the data key under the administrators' passwords takes an administrator's own password, on the page of the computer DataRelay runs on: the answer is a link to that page, to give to the person.")]
    [Authorize(Policy = nameof(Capability.ManageKeyPasswords))]
    [Mirrors("POST", "/api/key-passwords/on")]
    public static CallToolResult TurnOnKeyPasswords(IHttpContextAccessor http) =>
        OnThePage(http, Snapshots, "Put the data key under the administrators' passwords on the page, from the computer DataRelay runs on.");

    [McpServerTool(Name = "turn_off_key_passwords", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Giving the data key back to the system's protection takes an administrator's own password, on the page of the computer DataRelay runs on: the answer is a link to that page, to give to the person.")]
    [Authorize(Policy = nameof(Capability.ManageKeyPasswords))]
    [Mirrors("POST", "/api/key-passwords/off")]
    public static CallToolResult TurnOffKeyPasswords(IHttpContextAccessor http) =>
        OnThePage(http, Snapshots, "Give the data key back to the system's protection on the page, from the computer DataRelay runs on.");

    [McpServerTool(Name = "create_user", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A person's account comes with its password, so it is made by a person on the page: the answer is a link to that page, to give to the person. A service account, with no password, is made with create_service_account.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("POST", "/api/users")]
    public static CallToolResult CreateUser(IHttpContextAccessor http) =>
        OnThePage(http, "users", "Make the account and its password on the page.");

    [McpServerTool(Name = "set_user_password", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A person's new password is set by a person on the page: the answer is a link to that page, to give to the person.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("POST", "/api/users/{name}/password")]
    public static CallToolResult SetUserPassword(IHttpContextAccessor http) =>
        OnThePage(http, "users", "Set the password on the page.");

    [McpServerTool(Name = "set_credential", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("A connection string may hold a database password, so it is written by a person on the page: the answer is a link to that page, to give to the person. list_credentials gives the names already kept.")]
    [Authorize(Policy = nameof(Capability.ManageCredentials))]
    [Mirrors("PUT", "/api/credentials/{name}")]
    public static CallToolResult SetCredential(IHttpContextAccessor http) =>
        OnThePage(http, "stations", "Add the database, or change it, beside the stations.");

    // The URL elicitation goes back as the call's error, which a stateless
    // server can send: it makes no request of the client. A client that does
    // not know it shows the error's message, so the message carries the link
    // too. A stateless server never tells the elicitation completed, so its
    // id is only the one the protocol requires.
    private static CallToolResult OnThePage(IHttpContextAccessor http, string view, string what)
    {
        HttpRequest request = ToolRequest.Of(http).Request;
        string url = $"{UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase, "/")}#/{view}";
        throw new UrlElicitationRequiredException(
            $"This is done by a person on the studio's page: {url}",
            [new ElicitRequestParams { Mode = "url", ElicitationId = Guid.NewGuid().ToString("N"), Url = url, Message = what }]);
    }
}
