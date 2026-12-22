using System.ComponentModel;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

// The audit trail, for whoever audits it, and where it is copied to.
[McpServerToolType]
public static class AuditTools
{
    [McpServerTool(Name = "read_audit", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Entries of the audit log, newest first, each checked against the hash chain. Every filter is optional; next, when not null, is the before of the following page.")]
    [Authorize(Policy = nameof(Capability.ReadAudit))]
    [Mirrors("GET", "/api/audit")]
    public static Task<AuditPage> ReadAudit(
        AuditLog audit,
        [Description("The earliest time, inclusive, in ISO 8601 with its offset.")] DateTimeOffset? from = null,
        [Description("The latest time, exclusive, in ISO 8601 with its offset.")] DateTimeOffset? to = null,
        [Description("The name whoever acted gave, ignoring case.")] string? actor = null,
        [Description("One kind of change only.")] AuditAction? action = null,
        [Description("The station, account or certificate acted on, ignoring case.")] string? target = null,
        [Description("Only entries older than where the previous page stopped: its next, as given.")] AuditCursor? before = null,
        [Description("How many entries at most: 100 when not given, never more than 500.")] int? limit = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return audit.FindPageAsync(new AuditQuery(from, to, actor, action, target, before, limit ?? AuditQuery.DefaultLimit), ct);
    }

    [McpServerTool(Name = "verify_audit", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The whole audit log checked against its hash chain: how many entries, the first and last, and where the chain breaks if it does.")]
    [Authorize(Policy = nameof(Capability.ReadAudit))]
    [Mirrors("GET", "/api/audit/verify")]
    public static Task<AuditVerification> VerifyAudit(AuditLog audit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return audit.VerifyAsync(ct);
    }

    [McpServerTool(Name = "read_audit_copy", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Where the audit log is copied to (a syslog server over TLS), the certificates trusted for it, and how far the copy has got.")]
    [Authorize(Policy = nameof(Capability.ViewAuditCopy))]
    [Mirrors("GET", "/api/audit-copy")]
    public static AuditCopyView ReadAuditCopy(AuditCopySettings settings, AuditCopier copier) =>
        AuditCopyView.Of(settings, copier);
}
