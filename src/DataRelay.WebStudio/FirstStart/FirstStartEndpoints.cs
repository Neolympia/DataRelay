using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.FirstStart;

// The other way out of a first start, beside creating the first account:
// a snapshot with the key copy it opens under. Offered on the same terms as
// the first account, since it brings accounts as powerful: only while none
// exists, and from another computer only with the one-time code.
public static class FirstStartEndpoints
{
    public const long MaxBodyBytes = SnapshotEndpoints.MaxBodyBytes + KeyCopyEndpoints.MaxBodyBytes;

    // Carries the one-time code, which is asked before the body is read:
    // nobody is signed in, and whoever reaches the page could otherwise fill
    // the memory with bodies of the largest size.
    public const string CodeHeader = "X-DataRelay-Setup-Code";

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGroup("/api/first-start")
            .MapPost("/restore", RestoreAsync)
            .WithMetadata(
                new RequestSizeLimitAttribute(MaxBodyBytes),
                new RefusedBeforeTheBody(context => context.RequestServices.GetRequiredService<SetupGate>().WhyClosed(context, context.Request.Headers[CodeHeader])));
    }

    // A class, not a record: a record prints its fields, and this holds
    // passwords. The files are in base64.
    public sealed class RestoreRequest
    {
        public string? KeyCopy { get; init; }

        public string? KeyCopyPassword { get; init; }

        public string? Snapshot { get; init; }

        public string? SnapshotPassword { get; init; }
    }

    // Both files are read before anything changes, the snapshot under the
    // copy's key, so a pair that does not belong together, or a wrong
    // password, leaves the installation as it was. The gate is checked
    // before the body is read, so the page is no way to try passwords on a
    // copy.
    private static async Task<IResult> RestoreAsync(RestoreRequest body, HttpContext context, SetupGate gate, FirstStartRestore restore, AuditLog audit, StartAgain startAgain)
    {
        // Held from here to the end, so neither another restore nor the
        // first account starts meanwhile; given back on every way out but a
        // restore put in place.
        using IDisposable? turn = gate.TryTake();
        if (turn is null)
        {
            return gate.TakenRefusal();
        }

        byte[]? copy = CopyRequest.FileFrom(body.KeyCopy);
        if (copy is null)
        {
            return KeyCopyEndpoints.Refused(PasswordFileRefusal.Damaged);
        }

        byte[]? snapshotFile = CopyRequest.FileFrom(body.Snapshot);
        if (snapshotFile is null)
        {
            return SnapshotEndpoints.Refused(SnapshotRefusal.Damaged);
        }

        if (string.IsNullOrEmpty(body.KeyCopyPassword))
        {
            return KeyCopyEndpoints.Refused(PasswordFileRefusal.PasswordMismatch);
        }

        byte[] key;
        try
        {
            key = restore.OpenCopy(copy, new Secret(body.KeyCopyPassword));
        }
        catch (PasswordFileException e)
        {
            return KeyCopyEndpoints.Refused(e.Refusal);
        }

        try
        {
            SnapshotContent content;
            try
            {
                content = restore.ReadSnapshot(key, snapshotFile, string.IsNullOrEmpty(body.SnapshotPassword) ? null : new Secret(body.SnapshotPassword));
            }
            catch (SnapshotException e) when (e.Refusal == SnapshotRefusal.OtherKey)
            {
                return new Refusal("firstStart.notTogether", "The snapshot was not taken under the key this copy holds: they are of two installations, or the key changed in between.")
                    .As(StatusCodes.Status400BadRequest);
            }
            catch (SnapshotException e)
            {
                return SnapshotEndpoints.Refused(e.Refusal);
            }

            FirstStartRestore.Restored restored;
            try
            {
                restored = await restore.RunAsync(key, content, audit, new AuditActor(null, AuditActor.Setup, ThisComputer.Origin(context)));
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or AuditUnavailableException or CryptographicException)
            {
                return new Refusal("firstStart.notRestored", $"The restore could not be put in place ({e.Message}). Trying again sets aside what is left in a folder of its own, the key last.", new Dictionary<string, object> { ["reason"] = e.Message })
                    .As(StatusCodes.Status500InternalServerError);
            }

            gate.Restore();

            // Once the answer has gone: stopping first would cut it off.
            context.Response.OnCompleted(() =>
            {
                startAgain.Ask();
                return Task.CompletedTask;
            });
            return Results.Ok(new { setAsideIn = restored.SetAsideIn, snapshot = restored.Snapshot });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
