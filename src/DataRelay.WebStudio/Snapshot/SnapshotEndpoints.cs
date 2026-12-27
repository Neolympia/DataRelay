using System.Diagnostics;
using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Snapshot;

// The snapshot over HTTP. Every way goes into the audit log before anything
// is written, with names and counts and never a value; a password goes
// nowhere but into the file's encryption, and the file goes to the browser
// without staying in the data folder.
public static class SnapshotEndpoints
{
    // The largest file DataRelay writes, in base64, with room for the password.
    public const long MaxBodyBytes = (InstallationSnapshot.MaxFileBytes / 3L * 4L) + (64 * 1024);

    private const int MaxExportBodyBytes = 64 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/snapshot", Status).Requires(Capability.TakeSnapshots);

        RouteGroupBuilder changes = app.MapGroup("/api/snapshot");

        changes.MapPost("/export", ExportAsync)
            .Requires(Capability.TakeSnapshots)
            .WithMetadata(new RequestSizeLimitAttribute(MaxExportBodyBytes));

        changes.MapPost("/import", ImportAsync)
            .Requires(Capability.RestoreSnapshots)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        changes.MapPost("/cancel", async (HttpContext context, InstallationSnapshot snapshot, AuditLog audit, CancellationToken ct) =>
                (await SnapshotChanges.CancelAsync(snapshot, audit, AuditActor.Of(context), ct)).ToResult())
            .Requires(Capability.RestoreSnapshots);
    }

    // Classes, not records: a record prints its fields, and these hold a
    // password.
    public sealed class ExportRequest
    {
        // None, or empty, for a file sealed with the data key alone.
        public string? Password { get; init; }
    }

    public sealed class ImportRequest
    {
        // The snapshot file, in base64.
        public string? File { get; init; }

        public string? Password { get; init; }
    }

    public static SnapshotStatus Status(InstallationSnapshot snapshot, KeyCopies copies)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(copies);
        return snapshot.Status(copies.Due());
    }

    private static async Task<IResult> ExportAsync(ExportRequest body, HttpContext context, InstallationSnapshot snapshot, AuditLog audit, CancellationToken ct)
    {
        Secret? password = null;
        if (!string.IsNullOrEmpty(body.Password))
        {
            if (CopyRequest.PasswordRefusal(body.Password, context, "snapshot.passwordRefused", "a snapshot") is { } passwordRefused)
            {
                return passwordRefused;
            }

            password = new Secret(body.Password);
        }

        if (!snapshot.KeyWorks)
        {
            return KeyUnavailable();
        }

        using IDisposable? turn = snapshot.TryTakeTurn();
        if (turn is null)
        {
            return Busy();
        }

        SnapshotContent content;
        string stamp;
        try
        {
            (content, stamp) = await snapshot.CollectAsync(ct);
        }
        catch (SnapshotUnreadableException unreadable)
        {
            return new Refusal("snapshot.unreadable", "A file the snapshot takes will not be read, so no snapshot was made: another program holds it open, or DataRelay may not read it.", new Dictionary<string, object> { ["file"] = unreadable.File })
                .As(StatusCodes.Status409Conflict);
        }
        catch (SnapshotTooLargeException)
        {
            return TooLarge();
        }

        if (!snapshot.CanComeBack(content))
        {
            return Refused(SnapshotRefusal.NotRestorable);
        }

        byte[] file = snapshot.Write(content, password);
        if (file.Length > InstallationSnapshot.MaxFileBytes)
        {
            return TooLarge();
        }

        string detail = $"{snapshot.Summarize(content).Detail()}, under a password: {(password is null ? "no" : "yes")}, {IdOf(file)}";
        await audit.RecordAsync(
            new AuditRecord(AuditAction.SnapshotExported, AuditActor.Of(context), Detail: detail),
            () =>
            {
                snapshot.Made(stamp);
                return Task.CompletedTask;
            },
            ct);
        return Results.File(file, "application/octet-stream", snapshot.FileName());
    }

    // Tells one file from another in the audit log, so a snapshot brought can
    // be matched with the one taken: altered in between, it has another.
    private static string IdOf(byte[] file) => $"file SHA-256 {Convert.ToHexStringLower(SHA256.HashData(file))}";

    // The file is read before anything is recorded, so a wrong password or a
    // file of something else leaves no entry. The restorer's role goes with
    // the snapshot, since it decides which accounts the start puts back.
    private static async Task<IResult> ImportAsync(ImportRequest body, HttpContext context, InstallationSnapshot snapshot, UserStore users, AuditLog audit, CancellationToken ct)
    {
        if (users.Find(context.User.Identity?.Name ?? string.Empty) is not { } restorer)
        {
            return new Refusal("users.actorGone", "Your account is no longer there.").As(StatusCodes.Status409Conflict);
        }

        if (!snapshot.MayRestore(restorer.Role))
        {
            return new Refusal("snapshot.ownerWithFourEyes", "Four eyes are on: only an Owner restores a snapshot, since it puts stations online that nobody approved.")
                .As(StatusCodes.Status409Conflict);
        }

        byte[]? file = CopyRequest.FileFrom(body.File);
        if (file is null)
        {
            return Refused(SnapshotRefusal.Damaged);
        }

        if (!snapshot.KeyWorks)
        {
            return KeyUnavailable();
        }

        using IDisposable? turn = snapshot.TryTakeTurn();
        if (turn is null)
        {
            return Busy();
        }

        SnapshotContent content;
        try
        {
            content = snapshot.Read(file, string.IsNullOrEmpty(body.Password) ? null : new Secret(body.Password));
        }
        catch (SnapshotException refused)
        {
            return Refused(refused.Refusal);
        }

        SnapshotSummary summary = snapshot.Summarize(content);
        await audit.RecordAsync(
            new AuditRecord(AuditAction.SnapshotImported, AuditActor.Of(context), Detail: $"{summary.Detail()}, {IdOf(file)}"),
            () =>
            {
                snapshot.PutAside(content, restorer.Name, restorer.Role);
                return Task.CompletedTask;
            },
            ct);
        return Results.Ok(summary);
    }

    // The same codes wherever a snapshot is read, each written out whole, so
    // a search for a text of the page finds what sends it.
    public static IResult Refused(SnapshotRefusal refusal)
    {
        (string code, string message) = refusal switch
        {
            SnapshotRefusal.PasswordNeeded => ("snapshot.passwordNeeded", "This snapshot is under a password; type it to open the file."),
            SnapshotRefusal.PasswordMismatch => ("snapshot.passwordMismatch", "The password does not open this file, or the file was altered."),
            SnapshotRefusal.OtherKey => ("snapshot.otherKey", "This snapshot was made under another data key, or altered since: put that key back first."),
            SnapshotRefusal.NotRestorable => ("snapshot.notRestorable", "This snapshot holds what could not be put in place, or no owner's account."),
            SnapshotRefusal.Damaged => ("snapshot.damaged", "This is not a DataRelay snapshot, or it is damaged."),
            _ => throw new UnreachableException($"A snapshot refusal without a code: {refusal}"),
        };
        return new Refusal(code, message).As(StatusCodes.Status400BadRequest);
    }

    private static IResult KeyUnavailable() =>
        new Refusal("snapshot.keyUnavailable", "The key that encrypts what DataRelay keeps will not open, or nothing here can keep one.")
            .As(StatusCodes.Status409Conflict);

    private static IResult TooLarge() =>
        new Refusal("snapshot.tooLarge", "The data folder is larger than a snapshot can bring back, so this one would restore nothing.")
            .As(StatusCodes.Status500InternalServerError);

    private static IResult Busy() => SnapshotChanges.Busy.As(StatusCodes.Status409Conflict);
}
