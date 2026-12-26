using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Certificates;

// The PLC certificates over HTTP, for whoever manages them; who changes one
// comes from the request itself, and the change is CertificateChanges'.
public static class CertificateEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/certificates", (IPlcCertificates certificates, CancellationToken ct) => certificates.ListAsync(ct))
            .Requires(Capability.ManageCertificates)
            .WithMetadata(AskedByThePageItself.Mark);

        app.MapGet("/api/certificates/own", (OwnCertificateList own) => own.List())
            .Requires(Capability.ManageCertificates);

        RouteGroupBuilder changes = app.MapGroup("/api/certificates").TakesASmallBody();

        changes.MapPost("/{thumbprint}/trust", async (string thumbprint, ChangeReason? body, HttpContext context, CertificateChanges certificates, CancellationToken ct) =>
            (await certificates.TrustAsync(thumbprint, body?.Reason, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageCertificates);

        changes.MapPost("/{thumbprint}/distrust", async (string thumbprint, ChangeReason? body, HttpContext context, CertificateChanges certificates, CancellationToken ct) =>
            (await certificates.DistrustAsync(thumbprint, body?.Reason, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageCertificates);

        changes.MapPost("/{thumbprint}/discard", async (string thumbprint, ChangeReason? body, HttpContext context, CertificateChanges certificates, CancellationToken ct) =>
            (await certificates.DiscardAsync(thumbprint, body?.Reason, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageCertificates);
    }
}
