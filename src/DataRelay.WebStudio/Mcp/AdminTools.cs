using System.ComponentModel;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Aliases;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Role = DataRelay.WebStudio.Access.Role;

namespace DataRelay.WebStudio.Mcp;

// The administration: service accounts and their keys, roles, accounts
// removed, logs told back from their aliases. Where the audit log is copied
// to has no tool: it is the owner's alone, and no service is an owner. No
// tool takes a password: an argument passes through the model's context and
// its provider, where a secret cannot be taken back, so a
// person's account and its password are made on the page (PageTools). A key
// is the one secret a tool gives, once, as its route does: an AI that makes
// a service's key must be able to hand it on.
[McpServerToolType]
public static class AdminTools
{
    private const string UserName = "The account's name, as list_users gives it.";
    private const string RoleText = "The account's role, by name; the schema lists them.";
    private const string GrantsText = "Powers given on top of the role, by name; the schema lists them.";

    [McpServerTool(Name = "create_service_account", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("A new service account: it has no password and signs in only with an API key, made with create_api_key. The answer is the account, as list_users gives it.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("POST", "/api/users/services")]
    public static async Task<CallToolResult> CreateServiceAccount(
        IHttpContextAccessor http,
        AccountChanges accounts,
        [Description("The account's name.")] string? name = null,
        [Description(RoleText + " Observer when left out; at most Administrator, or Auditor.")] Role? role = null,
        [Description(GrantsText)] IReadOnlyList<Grant>? grants = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return ToolReply.Of(await accounts.AddServiceAsync(name, role, grants, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "set_user_access", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Replaces an account's role and grants with those given; only an account below your own role, with a role below yours and grants that fit it. An account below Administrator never becomes an Administrator, an Owner or an Auditor: it is deleted and added again with that role. The account's open sessions and live channels end, and its keys act with the new role from the next request. A role below Administrator also takes away that person's slot of the data key, while the key is under passwords. The answer is the account, as list_users gives it.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("PUT", "/api/users/{name}/access")]
    public static async Task<CallToolResult> SetUserAccess(
        [Description(UserName)] string name,
        IHttpContextAccessor http,
        AccountChanges accounts,
        [Description(RoleText)] Role? role = null,
        [Description(GrantsText)] IReadOnlyList<Grant>? grants = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return ToolReply.Of(await accounts.SetAccessAsync(name, role, grants, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "delete_user", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes an account for good, with its keys and its sessions; a person's slot of the data key goes with it. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("DELETE", "/api/users/{name}")]
    public static async Task<CallToolResult> DeleteUser(
        [Description(UserName)] string name,
        IHttpContextAccessor http,
        AccountChanges accounts,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return ToolReply.Of(await accounts.RemoveAsync(name, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "create_api_key", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("A new API key for a service account. The answer carries the key itself, this once and never again: DataRelay keeps only its hash. It passes through this conversation, so hand it on to where it is used and do not repeat it.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("POST", "/api/users/{name}/keys")]
    public static async Task<CallToolResult> CreateApiKey(
        [Description("The service account's name, as list_users gives it.")] string name,
        IHttpContextAccessor http,
        AccountChanges accounts,
        [Description("What the key is for, shown beside its id.")] string? label = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return ToolReply.Of(await accounts.CreateKeyAsync(name, label, ToolRequest.Actor(http), ct));
    }

    [McpServerTool(Name = "revoke_api_key", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Revokes a service account's API key: whoever holds it is refused from the next request on, this conversation too if it is the key in use. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.ManageUsers))]
    [Mirrors("DELETE", "/api/users/{name}/keys/{id}")]
    public static async Task<CallToolResult> RevokeApiKey(
        [Description("The service account's name, as list_users gives it.")] string name,
        [Description("The key's id, as list_users gives it.")] string id,
        IHttpContextAccessor http,
        AccountChanges accounts,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return ToolReply.Of(await accounts.RevokeKeyAsync(name, id, ToolRequest.Actor(http), ct));
    }

    // Not read-only: telling an alias back is recorded in the audit log.
    [McpServerTool(Name = "translate_logs", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Process log lines with each alias (alias- and eight hex digits) told back as the station, PLC, server or other name it stands for. Each translation that tells an alias back is recorded in the audit log, naming the aliases. The answer is the text and how many aliases it told back.")]
    [Authorize(Policy = nameof(Capability.TranslateLogs))]
    [Mirrors("POST", "/api/aliases/translate")]
    public static async Task<CallToolResult> TranslateLogs(
        IHttpContextAccessor http,
        LogTranslator translator,
        [Description("The log lines, as copied from the journal or the event log.")] string? text = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(translator);
        return ToolReply.Of(await translator.TranslateAsync(text, ToolRequest.Actor(http), ct));
    }
}
