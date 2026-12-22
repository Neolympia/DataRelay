using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.AuditCopy;

// Setting and stopping the log's copy, for its routes and its MCP tools
// alike. Every change of the destination is recorded before it takes effect,
// in the log it decides the copy of; asking again for the destination already
// set records nothing.
public sealed class AuditCopyChanges(AuditCopySettings settings, AuditCopier copier, AuditLog audit)
{
    public async Task<Reply> SetAsync(string? host, int? port, string? trustedCertificates, AuditActor actor, CancellationToken ct)
    {
        var target = new AuditCopyTarget(
            host?.Trim() ?? string.Empty,
            port ?? 0,
            string.IsNullOrWhiteSpace(trustedCertificates) ? null : trustedCertificates);

        if (target.Problem() is { } problem)
        {
            return Reply.No(problem, StatusCodes.Status400BadRequest);
        }

        if (target != settings.Current)
        {
            await RecordAsync(target, actor, ct);
        }

        return Reply.Ok(AuditCopyView.Of(settings, copier));
    }

    public async Task<Reply> StopAsync(AuditActor actor, CancellationToken ct)
    {
        if (settings.Current is not null)
        {
            await RecordAsync(null, actor, ct);
        }

        return Reply.NoContent;
    }

    private Task RecordAsync(AuditCopyTarget? target, AuditActor actor, CancellationToken ct)
    {
        AuditCopyTarget? before = settings.Current;
        var record = new AuditRecord(
            AuditAction.AuditCopyChanged,
            actor,
            target?.Destination ?? before?.Destination,
            Changes:
            [
                new AuditChange("destination", before?.Destination, target?.Destination),
                new AuditChange("trustedCertificates", FingerprintsOf(before), FingerprintsOf(target))
            ]);

        return audit.RecordAsync(record, () =>
        {
            settings.Save(target);
            return Task.CompletedTask;
        }, ct);
    }

    private static string? FingerprintsOf(AuditCopyTarget? target) =>
        target?.TrustedCertificates is null ? null : string.Join(", ", target.Fingerprints());
}
