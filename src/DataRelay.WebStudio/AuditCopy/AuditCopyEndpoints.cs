using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.AuditCopy;

// Where the log is copied to, and how that is going; the changes are
// AuditCopyChanges'.
public static class AuditCopyEndpoints
{
    // Plenty for a certificate chain in PEM.
    public const int MaxBodyBytes = 64 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/audit-copy", (AuditCopySettings settings, AuditCopier copier) => AuditCopyView.Of(settings, copier))
            .Requires(Capability.ViewAuditCopy)
            .WithMetadata(AskedByThePageItself.Mark);

        RouteGroupBuilder changes = app.MapGroup("/api/audit-copy");

        changes.MapPut(string.Empty, async (TargetRequest body, HttpContext context, AuditCopyChanges copy, CancellationToken ct) =>
                (await copy.SetAsync(body.Host, body.Port, body.TrustedCertificates, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageAuditCopy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        changes.MapDelete(string.Empty, async (HttpContext context, AuditCopyChanges copy, CancellationToken ct) =>
                (await copy.StopAsync(AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageAuditCopy);
    }

    public sealed class TargetRequest
    {
        public string? Host { get; init; }

        public int? Port { get; init; }

        public string? TrustedCertificates { get; init; }
    }
}
