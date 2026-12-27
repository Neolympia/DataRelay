using System.Collections.Concurrent;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Access;

// Accounts, for whoever may manage them, and each person's own password.
// Nothing here ever returns a password hash: an account is shown as
// AccountViews describes it.
public static class UserEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/users", (HttpContext context, UserStore users, IAdministratorSlots slots) => Results.Ok(AccountViews.List(users, slots, context.User.Identity!.Name!)))
            .Requires(Capability.ManageUsers);

        RouteGroupBuilder manage = app.MapGroup("/api/users")
            .WithMetadata(new RequestSizeLimitAttribute(AccessEndpoints.MaxBodyBytes))
            .Requires(Capability.ManageUsers);

        manage.MapPost("/", async (NewAccount body, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.AddPersonAsync(body.Name, body.Password, body.Role, body.Grants, AuditActor.Of(context), ct)).ToResult());

        manage.MapPost("/services", async (NewService body, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.AddServiceAsync(body.Name, body.Role, body.Grants, AuditActor.Of(context), ct)).ToResult());

        manage.MapPost("/{name}/keys", async (string name, KeyRequest body, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.CreateKeyAsync(InPath(name), body.Label, AuditActor.Of(context), ct)).ToResult());

        manage.MapDelete("/{name}/keys/{id}", async (string name, string id, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.RevokeKeyAsync(InPath(name), id, AuditActor.Of(context), ct)).ToResult());

        manage.MapPut("/{name}/access", async (string name, AccessChoice body, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.SetAccessAsync(InPath(name), body.Role, body.Grants, AuditActor.Of(context), ct)).ToResult());

        manage.MapPost("/{name}/password", async (string name, PasswordChoice body, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.SetPasswordAsync(InPath(name), body.Password, AuditActor.Of(context), ct)).ToResult());

        manage.MapDelete("/{name}", async (string name, HttpContext context, AccountChanges accounts, CancellationToken ct) =>
            (await accounts.RemoveAsync(InPath(name), AuditActor.Of(context), ct)).ToResult());

        // Anyone signed in may change their own password, given the current
        // one: a session left open on a shared panel must not be enough.
        // An administrator's slot of the data key follows: the next start takes
        // the new password, not the old one.
        //
        // One change at a time for each account, another meanwhile refused:
        // each holds the slots' turn, which every administrator's sign-in
        // waits for, and one person's requests could keep it taken for good.
        var changing = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        app.MapPost("/api/access/password", async (OwnPassword body, HttpContext context, UserStore users, SignInThrottle throttle, AuditLog audit, IAdministratorSlots slots, CancellationToken ct) =>
            {
                string name = context.User.Identity!.Name!;
                if (!changing.TryAdd(name, true))
                {
                    return new Refusal("access.passwordChangeBusy", "Your password is being changed already; try again in a few seconds.")
                        .As(StatusCodes.Status409Conflict);
                }

                try
                {
                    return await ChangeOwnPasswordAsync(name, body, context, users, throttle, audit, slots, ct);
                }
                finally
                {
                    changing.TryRemove(name, out _);
                }
            })
            .WithMetadata(new RequestSizeLimitAttribute(AccessEndpoints.MaxBodyBytes))
            .RequireAuthorization();
    }

    private static async Task<IResult> ChangeOwnPasswordAsync(
        string name, OwnPassword body, HttpContext context, UserStore users, SignInThrottle throttle, AuditLog audit, IAdministratorSlots slots, CancellationToken ct)
    {
        (UserAccount? verified, IResult? refusal) = await PasswordCheck.VerifyAsync(
            users, throttle, audit, context, name, body.Current ?? string.Empty, StatusCodes.Status403Forbidden);
        if (verified is null)
        {
            return refusal!;
        }

        UserAccount? changed = null;
        Reply answer = await AccountRefusedException.ReplyAsync(async () =>
        {
            // The password's rules before the slot, so the slot never
            // takes one the account would refuse.
            UserStore.PasswordOrRefuse(body.Password);
            return await slots.RewriteAroundAsync(name, new Secret(body.Password), async () =>
            {
                changed = await users.SetOwnPasswordAsync(verified, body.Password, AuditActor.Of(context), ct);
                return Reply.Done;
            }, ct);
        });

        // The new stamp ends every session of this account, this one
        // included, so it is opened again here, once the password is
        // kept: a failure now must not put the slot back under the old.
        if (changed is not null)
        {
            await AccessSetup.SignInAsync(context, changed);
        }

        return answer.ToResult();
    }

    // A slash inside a path's segment stays written as %2F, and an account
    // named before the rules of AccountName may hold one: it has to be reached
    // to be removed.
    private static string InPath(string name) => name.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);

    public sealed record NewAccount(string? Name, string? Password, Role? Role, IReadOnlyList<Grant>? Grants);

    public sealed record NewService(string? Name, Role? Role, IReadOnlyList<Grant>? Grants);

    public sealed record KeyRequest(string? Label);

    public sealed record AccessChoice(Role? Role, IReadOnlyList<Grant>? Grants);

    public sealed record PasswordChoice(string? Password);

    public sealed record OwnPassword(string? Current, string? Password);
}
