using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Unlock;

// Turning the administrators' passwords on and off, for the administrator
// alone, where the page that unlocks answers (KeyPasswords.WhyNotHere), and
// with their own password typed again: a
// session left open elsewhere must not be enough to stop the plant at the
// next restart, nor to take that protection away. Each change goes into the
// audit log before it is made.
public static class KeyPasswordEndpoints
{
    private const int MaxBodyBytes = 4 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/key-passwords", (HttpContext context, KeyPasswords passwords) => KeyPasswordsView.Of(context, passwords))
            .Requires(Capability.ManageKeyPasswords);

        RouteGroupBuilder changes = app.MapGroup("/api/key-passwords")
            .Requires(Capability.ManageKeyPasswords);
        changes.MapPost("/on", TurnOnAsync).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
        changes.MapPost("/off", TurnOffAsync).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
    }

    // A class, not a record: a record prints its fields, and this holds a
    // password.
    public sealed class PasswordRequest
    {
        public string? Password { get; init; }
    }

    private static async Task<IResult> TurnOnAsync(
        PasswordRequest body, HttpContext context, KeyPasswords passwords, AdministratorSlots slots, UserStore users, SignInThrottle throttle, AuditLog audit, CancellationToken ct)
    {
        (UserAccount? verified, IResult? refused) = await WhyNotAsync(body, context, passwords, users, throttle, audit, wantOn: true);
        if (refused is not null)
        {
            return refused;
        }

        // An account changed meanwhile has lost its session too.
        return await ChangeAsync(async () => await slots.TryTurnOnAsync(verified!, new Secret(body.Password!), AuditActor.Of(context), ct)
            ? Results.Ok()
            : Results.Unauthorized());
    }

    private static async Task<IResult> TurnOffAsync(
        PasswordRequest body, HttpContext context, KeyPasswords passwords, UserStore users, SignInThrottle throttle, AuditLog audit, CancellationToken ct)
    {
        (UserAccount? _, IResult? refused) = await WhyNotAsync(body, context, passwords, users, throttle, audit, wantOn: false);
        if (refused is not null)
        {
            return refused;
        }

        return await ChangeAsync(async () =>
        {
            await audit.RecordAsync(new AuditRecord(AuditAction.KeyPasswordsOff, AuditActor.Of(context)), () =>
            {
                passwords.TurnOff();
                return Task.CompletedTask;
            }, ct);
            return Results.Ok();
        });
    }

    private static async Task<IResult> ChangeAsync(Func<Task<IResult>> change)
    {
        try
        {
            return await change();
        }
        catch (InvalidOperationException e)
        {
            return new Refusal("keyPasswords.notChanged", $"The data key could not be kept anew ({e.Message}).")
                .As(StatusCodes.Status409Conflict);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return KeyPasswords.NotChanged().ToResult();
        }
    }

    // The account of whoever asks, with no refusal, when the change may go on.
    private static async Task<(UserAccount? Verified, IResult? Refusal)> WhyNotAsync(
        PasswordRequest body, HttpContext context, KeyPasswords passwords, UserStore users, SignInThrottle throttle, AuditLog audit, bool wantOn)
    {
        if (passwords.WhyNotHere(context) is { } elsewhere)
        {
            return (null, elsewhere);
        }

        if (passwords.On == wantOn)
        {
            return (null, new Refusal(wantOn ? "keyPasswords.alreadyOn" : "keyPasswords.alreadyOff", wantOn ? "The data key is under the administrators' passwords already." : "The data key is not under passwords.")
                .As(StatusCodes.Status409Conflict));
        }

        string name = context.User.Identity!.Name!;
        return await PasswordCheck.VerifyAsync(
            users, throttle, audit, context, name, body.Password ?? string.Empty, StatusCodes.Status403Forbidden);
    }
}
