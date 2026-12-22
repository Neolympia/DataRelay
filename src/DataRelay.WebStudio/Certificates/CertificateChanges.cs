using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Certificates;

// Trusting, distrusting and discarding a PLC's certificate, for its route and
// its MCP tool alike. Each change goes into the audit log before it is made,
// naming the certificate by thumbprint and subject; a reason is welcome but
// not asked for: what a certificate change does is plain from the
// certificate, unlike a change to what runs on the plant.
public sealed class CertificateChanges(IPlcCertificates certificates, AuditLog audit, StationSupervisor supervisor)
{
    private static readonly Reply NotFound = Reply.No(
        new Refusal("certificate.notFound", "No such certificate stands where this change expects it; the list may be out of date."),
        StatusCodes.Status404NotFound);

    // The stations that presented the certificate are waiting between two
    // attempts to connect, up to the longest wait: whoever trusts it wants to
    // see them connect now, so they try again at once.
    public Task<Reply> TrustAsync(string thumbprint, string? reason, AuditActor actor, CancellationToken ct) =>
        ChangeAsync(new Change(thumbprint, reason, CertificateStanding.Rejected, AuditAction.CertificateTrusted, certificates.TrustAsync, RetryItsStations), actor, ct);

    public Task<Reply> DistrustAsync(string thumbprint, string? reason, AuditActor actor, CancellationToken ct) =>
        ChangeAsync(new Change(thumbprint, reason, CertificateStanding.Trusted, AuditAction.CertificateDistrusted, certificates.DistrustAsync, Nothing), actor, ct);

    public Task<Reply> DiscardAsync(string thumbprint, string? reason, AuditActor actor, CancellationToken ct) =>
        ChangeAsync(new Change(thumbprint, reason, CertificateStanding.Rejected, AuditAction.CertificateDiscarded, certificates.DiscardAsync, Nothing), actor, ct);

    private static void Nothing(PlcCertificate certificate)
    {
    }

    private void RetryItsStations(PlcCertificate certificate)
    {
        foreach (string station in certificate.Stations)
        {
            supervisor.RetryNow(station);
        }
    }

    // The certificate is looked up first, so the log never records a change
    // to a certificate that was not there. One that moves between the look
    // and the change - another operator was quicker - leaves a failed change
    // in the log after its entry.
    private async Task<Reply> ChangeAsync(Change change, AuditActor actor, CancellationToken ct)
    {
        string? reason = ChangeReason.Given(change.Reason);
        if (reason is not null && ChangeReason.IsTooLong(reason))
        {
            return Reply.No(
                new Refusal(
                    "certificate.reasonTooLong",
                    $"Say why in at most {ChangeReason.MaxLength} characters, or not at all.",
                    new Dictionary<string, object> { ["max"] = ChangeReason.MaxLength }),
                StatusCodes.Status400BadRequest);
        }

        PlcCertificate? certificate = (await certificates.ListAsync(ct)).FirstOrDefault(candidate =>
            candidate.Standing == change.From && string.Equals(candidate.Thumbprint, change.Thumbprint, StringComparison.OrdinalIgnoreCase));
        if (certificate is null)
        {
            return NotFound;
        }

        try
        {
            await audit.RecordAsync(
                new AuditRecord(change.Action, actor, certificate.Thumbprint, reason, Detail: certificate.Subject),
                async () =>
                {
                    if (!await change.Make(certificate.Thumbprint, CancellationToken.None))
                    {
                        throw new CertificateMovedException();
                    }
                },
                ct);
        }
        catch (CertificateMovedException)
        {
            return NotFound;
        }

        change.Then(certificate);
        return Reply.NoContent;
    }

    private sealed record Change(
        string Thumbprint,
        string? Reason,
        CertificateStanding From,
        AuditAction Action,
        Func<string, CancellationToken, Task<bool>> Make,
        Action<PlcCertificate> Then);

    private sealed class CertificateMovedException : Exception
    {
        public CertificateMovedException()
            : base("The certificate moved before the change could be made.")
        {
        }
    }
}
