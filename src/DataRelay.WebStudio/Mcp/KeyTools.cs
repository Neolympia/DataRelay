using System.ComponentModel;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// How the data key and the data folder are kept safe: when the last copies
// were made and whether new ones are due. Never the key itself: the copies
// are made on the page (PageTools). Discarding a snapshot waiting to be
// restored takes no secret, so it is a tool here, beside the snapshot's
// state.
[McpServerToolType]
public static class KeyTools
{
    [McpServerTool(Name = "read_key_copy", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("When the last key copy (the data key under a password) was made here, and whether a new one is due.")]
    [Authorize(Policy = nameof(Capability.ManageKeyCopy))]
    [Mirrors("GET", "/api/key-copy")]
    public static KeyCopyStatus ReadKeyCopy(KeyCopies copies)
    {
        ArgumentNullException.ThrowIfNull(copies);
        return copies.Status();
    }

    [McpServerTool(Name = "read_snapshot", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("When the last snapshot of the data folder was made, whether a new one is due, and whether one waits to be restored at the next start.")]
    [Authorize(Policy = nameof(Capability.TakeSnapshots))]
    [Mirrors("GET", "/api/snapshot")]
    public static SnapshotStatus ReadSnapshot(InstallationSnapshot snapshot, KeyCopies copies) =>
        SnapshotEndpoints.Status(snapshot, copies);

    [McpServerTool(Name = "read_key_passwords", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Whether the data key is kept under the administrators' passwords instead of the system's protection, and whether this request comes from the computer DataRelay runs on, where alone it can be changed.")]
    [Authorize(Policy = nameof(Capability.ManageKeyPasswords))]
    [Mirrors("GET", "/api/key-passwords")]
    public static KeyPasswordsView ReadKeyPasswords(IHttpContextAccessor http, KeyPasswords passwords) =>
        KeyPasswordsView.Of(ToolRequest.Of(http), passwords);

    [McpServerTool(Name = "cancel_snapshot_restore", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Discards the snapshot waiting to be restored at the next start, which then starts with the data folder as it is. The answer is null, as the route's is empty.")]
    [Authorize(Policy = nameof(Capability.RestoreSnapshots))]
    [Mirrors("POST", "/api/snapshot/cancel")]
    public static async Task<CallToolResult> CancelSnapshotRestore(IHttpContextAccessor http, InstallationSnapshot snapshot, AuditLog audit, CancellationToken ct = default) =>
        ToolReply.Of(await SnapshotChanges.CancelAsync(snapshot, audit, ToolRequest.Actor(http), ct));
}
