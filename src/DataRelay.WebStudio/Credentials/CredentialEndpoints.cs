using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Credentials;

// Credentials kept encrypted, set over HTTP for whoever edits the plant: the
// service account cannot be logged into, so the value has to reach the running
// program. Who changes one comes from the request itself, and the change is
// CredentialChanges'.
public static class CredentialEndpoints
{
    // Far more than any connection string; it keeps a hostile body from
    // costing more than reading it.
    private const int MaxBodyBytes = 16 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/credentials", (CredentialRegister register, CancellationToken ct) => register.ListAsync(ct))
            .Requires(Capability.ManageCredentials);

        app.MapGet("/api/credentials/standings", (DatabaseStandings standings, CancellationToken ct) => standings.ListAsync(ct))
            .Requires(Capability.ManageCredentials)
            .WithMetadata(AskedByThePageItself.Mark);

        RouteGroupBuilder changes = app.MapGroup("/api/credentials");

        changes.MapPost("/{name}/check", async (string name, DatabaseStandings standings, CancellationToken ct) =>
            (await standings.CheckAsync(name, ct)).ToResult())
            .Requires(Capability.ManageCredentials);

        changes.MapPost("/check", async (TypedConnection body, HttpContext context, DatabaseStandings standings, CancellationToken ct) =>
            (await standings.TryAsync(body, AuditActor.Of(context).Name ?? string.Empty, ct)).ToResult())
            .Requires(Capability.ManageCredentials)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        changes.MapPut("/{name}", async (string name, TypedConnection body, HttpContext context, CredentialChanges credentials, CancellationToken ct) =>
            (await credentials.SetAsync(name, body, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageCredentials)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        changes.MapDelete("/{name}", async (string name, HttpContext context, CredentialChanges credentials, CancellationToken ct) =>
            (await credentials.RemoveAsync(name, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.ManageCredentials);
    }
}
