using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Audit;

// The log, for whoever may read it: an auditor, an administrator or an owner.
public static class AuditEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/audit", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            string? actor,
            AuditAction? action,
            string? target,
            AuditCursor? before,
            int? limit,
            AuditLog audit,
            CancellationToken ct) =>
            Results.Ok(await audit.FindPageAsync(new AuditQuery(from, to, actor, action, target, before, limit ?? AuditQuery.DefaultLimit), ct)))
            .Requires(Capability.ReadAudit);

        app.MapGet("/api/audit/verify", (AuditLog audit, CancellationToken ct) => audit.VerifyAsync(ct))
            .Requires(Capability.ReadAudit);
    }
}
