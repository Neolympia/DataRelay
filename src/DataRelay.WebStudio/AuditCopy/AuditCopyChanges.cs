using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.AuditCopy;

// Setting and stopping the log's copy, for its routes and its MCP tools
// alike. Every change of the destination is recorded before it takes effect,
// in the log it decides the copy of; asking again for the destination already
// set records nothing. One at a time: an entry says what the destination was,
// and another change between the reading and the entry would leave one that
// says otherwise.
public sealed class AuditCopyChanges(AuditCopySettings settings, AuditCopier copier, AuditLog audit) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    public void Dispose() => _turn.Dispose();

    public async Task<Reply> SetAsync(string? host, int? port, string? trustedCertificates, AuditActor actor, CancellationToken ct)
    {
        var target = new AuditCopyTarget(
            host?.Trim() ?? string.Empty,
            port ?? 0,
            string.IsNullOrWhiteSpace(trustedCertificates) ? null : trustedCertificates);

        // A server's own file often holds its key beside its certificate.
        // Refused rather than left out, so that who gave it knows it has left
        // the server.
        if (PemText.HoldsPrivateKey(trustedCertificates ?? string.Empty))
        {
            return Reply.No(new Refusal("auditCopy.privateKey", "The text holds a private key: give the certificate alone."), StatusCodes.Status400BadRequest);
        }

        if (target.Problem() is { } problem)
        {
            return Reply.No(problem, StatusCodes.Status400BadRequest);
        }

        await ChangeAsync(target with { TrustedCertificates = target.CertificatesAlone() }, actor, ct);
        return Reply.Ok(AuditCopyView.Of(settings, copier));
    }

    public async Task<Reply> StopAsync(AuditActor actor, CancellationToken ct)
    {
        await ChangeAsync(null, actor, ct);
        return Reply.NoContent;
    }

    private async Task ChangeAsync(AuditCopyTarget? target, AuditActor actor, CancellationToken ct)
    {
        await _turn.WaitAsync(ct);
        try
        {
            if (target != settings.Current)
            {
                await RecordAsync(settings.Current, target, actor, ct);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    private Task RecordAsync(AuditCopyTarget? before, AuditCopyTarget? target, AuditActor actor, CancellationToken ct)
    {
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
