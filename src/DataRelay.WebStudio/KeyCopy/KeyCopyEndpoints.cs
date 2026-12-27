using System.Diagnostics;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.KeyCopy;

// The key copy over HTTP, for the owner alone and with their own password
// typed again: whoever holds the key reads every account and can seal a
// snapshot of their own making, so a session left open must not be enough to
// take it away. A copy goes into the audit log before it is written, naming
// the key by DataSeal.IdOf, which does not reveal it; the file's password
// goes nowhere but into the file's encryption,
// and the file goes to the browser without staying in the data folder. A copy
// is put back only through the routes served while the key will not open or
// is locked (LostKeyEndpoints, UnlockEndpoints): while it opens, the key in
// use is the one that opens what is kept.
public static class KeyCopyEndpoints
{
    // A key copy is under a hundred bytes; this holds it many times over,
    // base64, password and code included, and keeps a hostile upload from
    // costing more than reading it.
    public const int MaxBodyBytes = 4 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/key-copy", (KeyCopies copies) => copies.Status())
            .Requires(Capability.ManageKeyCopy);

        app.MapPost("/api/key-copy/export", ExportAsync)
            .Requires(Capability.ManageKeyCopy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
    }

    // A class, not a record: a record prints its fields, and this holds
    // passwords.
    public sealed class ExportRequest
    {
        // The file's.
        public string? Password { get; init; }

        // The one of the account that asks.
        public string? OwnPassword { get; init; }
    }

    private static async Task<IResult> ExportAsync(
        ExportRequest body, HttpContext context, KeyCopies copies, UserStore users, SignInThrottle throttle, AuditLog audit, CancellationToken ct)
    {
        if (CopyRequest.PasswordRefusal(body.Password, context, "keyCopy.passwordRefused", "a key copy") is { } refused)
        {
            return refused;
        }

        (UserAccount? verified, IResult? unverified) = await PasswordCheck.VerifyAsync(
            users, throttle, audit, context, context.User.Identity!.Name!, body.OwnPassword ?? string.Empty, StatusCodes.Status403Forbidden);
        if (unverified is not null)
        {
            return unverified;
        }

        return await GiveAsync(verified!, new Secret(body.Password!), AuditActor.Of(context), copies, users, audit, ct);
    }

    // The copy for the account as it was when its password was checked, if it
    // is still that account and still the owner's: one demoted, removed or
    // given another password meanwhile has lost its session too.
    public static async Task<IResult> GiveAsync(
        UserAccount verified, Secret password, AuditActor by, KeyCopies copies, UserStore users, AuditLog audit, CancellationToken ct)
    {
        using IDisposable? turn = copies.TryTakeTurn();
        if (turn is null)
        {
            return Busy();
        }

        if (users.Find(verified.Name) is not { } now || now.Stamp != verified.Stamp || !now.Capabilities.Contains(Capability.ManageKeyCopy))
        {
            return Results.Unauthorized();
        }

        byte[] file = await audit.RecordAsync(
            new AuditRecord(AuditAction.KeyCopyExported, by, Detail: copies.KeyInUse),
            () => Task.FromResult(copies.Write(password)),
            ct);
        return Results.File(file, "application/octet-stream", copies.FileName());
    }

    // The same codes wherever a key copy is read, each written out whole, so
    // a search for a text of the page finds what sends it.
    public static IResult Refused(PasswordFileRefusal refusal)
    {
        (string code, string message) = refusal switch
        {
            PasswordFileRefusal.PasswordMismatch => ("keyCopy.passwordMismatch", "The password does not open this file, or the file was altered."),
            PasswordFileRefusal.Damaged => ("keyCopy.damaged", "This is not a key copy, or it is damaged."),
            _ => throw new UnreachableException($"A key copy refusal without a code: {refusal}"),
        };
        return new Refusal(code, message).As(StatusCodes.Status400BadRequest);
    }

    public static IResult Busy() =>
        new Refusal("keyCopy.busy", "A key copy is being written or read already; try again in a few seconds.")
            .As(StatusCodes.Status409Conflict);
}
