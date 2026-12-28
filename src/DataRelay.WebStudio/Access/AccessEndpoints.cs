using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Access;

// Who is signed in, the first account, signing in and out, and an owner's way
// back in. Everything here is reachable without a session, since it is how
// one is obtained.
public static class AccessEndpoints
{
    // A name, a password and a few choices: whoever reaches the sign-in,
    // signed in or not, must not make the studio read megabytes for them, nor
    // hash a password of any length.
    public const int MaxBodyBytes = 4 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // keyPasswordsOffered: the first account may put the data key under
        // its password from here, as the setup below allows. The version is
        // told only to who is signed in: to anyone else it would say which
        // known vulnerabilities to try.
        // offer: the roles and grants this person may give, empty for whoever
        // manages no account.
        app.MapGet("/api/access", (HttpContext context, SetupGate gate, UserStore users, IAdministratorSlots slots) =>
        {
            UserAccount? account = context.User.Identity?.IsAuthenticated == true ? users.Find(context.User.Identity.Name!) : null;
            return Results.Ok(new
            {
                setupRequired = gate.IsOpen,
                accountsMissing = gate.AccountsMissing,
                keyPasswordsOffered = gate.IsOpen && slots.WhyNotHere(context) is null,
                restarting = gate.Restoring,
                user = context.User.Identity?.IsAuthenticated == true
                    ? new
                    {
                        name = context.User.Identity.Name,
                        language = account?.Language,
                        still = account?.Still ?? false,
                        role = account?.Role,
                        grants = account?.Grants,
                        offer = account is null ? [] : RoleHierarchy.Offer(account),
                        capabilities = context.User.FindAll(StudioClaims.Capability).Select(claim => claim.Value),
                        version = DataRelayVersion.Text
                    }
                    : null
            });
        });

        RouteGroupBuilder changes = app.MapGroup("/api/access")
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        // The first account is an owner: with nobody above it, it is the one
        // that can give every other role.
        // KeyPasswords asks for a password at every restart from the start,
        // under the first account's slot; only from this computer, as turning
        // them on later from the settings.
        changes.MapPost("/setup", async (FirstAccount body, HttpContext context, SetupGate gate, UserStore users, SignInThrottle throttle, IAdministratorSlots slots, CancellationToken ct) =>
        {
            if (body.KeyPasswords && slots.WhyNotHere(context) is { } elsewhere)
            {
                return elsewhere;
            }

            if (gate.WhyClosed(context, body.Code) is { } closed)
            {
                return closed;
            }

            // Held while the account is made, so no restore replaces the key
            // it is sealed under meanwhile.
            using IDisposable? turn = gate.TryTake();
            if (turn is null)
            {
                return gate.TakenRefusal();
            }

            // Nobody is signed in yet: the first account is recorded as
            // having created itself, from wherever the request came.
            AuditActor founder = AuditActor.Of(context, body.Name?.Trim() ?? string.Empty, AuditActor.Setup);
            string password = body.Password ?? string.Empty;
            Reply answer = await AccountRefusedException.ReplyAsync(async () =>
            {
                UserAccount user = await users.AddFirstAsync(body.Name ?? string.Empty, password, founder, ct);
                if (Languages.IsSupported(body.Language))
                {
                    await users.SetLanguageAsync(user.Name, body.Language, ct);
                }

                PasswordCheck.SignedInFrom(throttle, context, user.Name);
                await AccessSetup.SignInAsync(context, user);
                bool keyPasswordsOn = body.KeyPasswords && await slots.TurnOnAtFirstStartAsync(user, new Secret(password), founder, ct);
                return Reply.Ok(new { keyPasswords = keyPasswordsOn });
            });
            return answer.ToResult();
        });

        // An administrator's slot of the data key, when the passwords are on
        // and they lack one, is given after the sign-in is recorded: it is the
        // only moment DataRelay knows their password.
        changes.MapPost("/sign-in", async (Credentials body, HttpContext context, UserStore users, SignInThrottle throttle, AuditLog audit, IAdministratorSlots slots, CancellationToken ct) =>
        {
            (UserAccount? user, IResult? refusal) = await PasswordCheck.VerifyAsync(
                users, throttle, audit, context, body.Name ?? string.Empty, body.Password ?? string.Empty, StatusCodes.Status401Unauthorized);
            if (user is null)
            {
                return refusal!;
            }

            AuditActor actor = AuditActor.Of(context, user.Name, AuditActor.Password);
            await audit.RecordAsync(new AuditRecord(AuditAction.SignedIn, actor, user.Name), () => AccessSetup.SignInAsync(context, user), ct);
            await slots.GiveAtSignInAsync(user, new Secret(body.Password!), actor, ct);
            return Results.Ok();
        });

        changes.MapPost("/sign-out", async (HttpContext context, UserStore users, ClosedSessions closed, AuditLog audit, CancellationToken ct) =>
        {
            // A key has no session to close, and an entry for each time one asks
            // would fill the log.
            if (context.User.Identity?.IsAuthenticated == true && AuditActor.Of(context) is { Via: AuditActor.Session } actor)
            {
                await audit.RecordAsync(new AuditRecord(AuditAction.SignedOut, actor, context.User.Identity.Name), ct);
            }

            await AccessSetup.SignOutAsync(context, users, closed, ct);
            return Results.Ok();
        });

        // Nobody is signed in, so the entry names the system's account at the
        // channel's other end alone.
        changes.MapPost("/recover", async (Recovery body, HttpContext context, OwnerRecovery recovery, CancellationToken ct) =>
            ThisComputer.OverChannel(context)
                ? (await recovery.RunAsync(body.Name, body.Password, new AuditActor(null, AuditActor.Terminal, ThisComputer.Origin(context)), ct)).ToResult()
                : new Refusal("access.recoverFromTerminal", "An owner's password is recovered only from a terminal on the computer DataRelay runs on, with DataRelay accounts recover.")
                    .As(StatusCodes.Status403Forbidden));

        changes.MapPost("/language", async (LanguageChoice body, HttpContext context, UserStore users, CancellationToken ct) =>
        {
            if (!Languages.IsSupported(body.Language))
            {
                return new Refusal("access.languageUnknown", $"Languages are {string.Join(", ", Languages.Supported)}.")
                    .As(StatusCodes.Status400BadRequest);
            }

            await users.SetLanguageAsync(context.User.Identity!.Name!, body.Language, ct);
            return Results.Ok();
        }).RequireAuthorization();

        // The page drawn still or moving, by the person's choice and not by
        // their computer's: a body that does not say which is a bad request.
        changes.MapPost("/motion", async (MotionChoice body, HttpContext context, UserStore users, CancellationToken ct) =>
        {
            if (body.Still is not { } still)
            {
                return new Refusal("access.motionMissing", "Say whether the page keeps still: {\"still\": true} or false.")
                    .As(StatusCodes.Status400BadRequest);
            }

            await users.SetStillAsync(context.User.Identity!.Name!, still, ct);
            return Results.Ok();
        }).RequireAuthorization();
    }

    // Classes, not records: a record prints its fields, and these hold a
    // password.
    public sealed class Credentials
    {
        public string? Name { get; init; }

        public string? Password { get; init; }
    }

    public sealed class Recovery
    {
        public string? Name { get; init; }

        public string? Password { get; init; }
    }

    // Language carries the one the page was showing while the first account
    // was created, so it becomes that account's own.
    public sealed class FirstAccount
    {
        public string? Name { get; init; }

        public string? Password { get; init; }

        public string? Code { get; init; }

        public string? Language { get; init; }

        public bool KeyPasswords { get; init; }
    }

    public sealed record LanguageChoice(string? Language);

    public sealed record MotionChoice(bool? Still);
}
