using System.Globalization;
using System.Security.Claims;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace DataRelay.WebStudio.Access;

// Sign-in with a session cookie, and one authorization policy per capability.
// The cookie only says who someone is and when they signed in; what they may
// do is looked up again on every request, so a role taken away or a password
// changed ends their sessions at once.
public static class AccessSetup
{
    private const string EitherScheme = "DataRelay";
    private const string StampClaim = "datarelay:stamp";
    private const string SignedInClaim = "datarelay:signed-in";
    private const string SessionClaim = "datarelay:session";

    // Idle sessions end after half an hour; none lasts beyond a working shift.
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan LongestSession = TimeSpan.FromHours(12);

    // How far a clock put right by a time server steps back while people work.
    private static readonly TimeSpan ClockSteps = TimeSpan.FromMinutes(5);

    // Where the accounts and what guards them are kept, under the data key: the
    // names of who signs in, and from where, are no business of the disk's.
    public static SealedFolder FolderIn(string dataDirectory, DataSeal seal) => new(dataDirectory, "access", seal);

    // The keys that sign the cookie, sealed under the data key with the rest
    // of DataRelay's data, so a restart does not sign everybody out.
    public static IServiceCollection AddSessionKeys(this IServiceCollection services, string dataDirectory, DataSeal seal)
    {
        services.AddDataProtection().SetApplicationName("DataRelay");
        return services.Configure<KeyManagementOptions>(options =>
        {
            options.XmlRepository = new SessionKeyRing(SessionKeyRing.FolderIn(dataDirectory, seal));
            options.XmlEncryptor = new SealedByTheRing();
        });
    }

    public static IServiceCollection AddAccess(this IServiceCollection services, UserStore users, string dataDirectory, DataSeal seal, bool stationsKept)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        SealedFolder folder = FolderIn(dataDirectory, seal);
        services.AddSingleton(users);
        services.AddSingleton(new SetupGate(users, stationsKept));
        services.AddSingleton(new SignInThrottle(TimeProvider.System, folder));
        services.AddSingleton(new ClosedSessions(TimeProvider.System, folder));
        services.AddSingleton<CapabilitiesNow>(provider => caller => StillValid(caller, users, provider.GetRequiredService<ClosedSessions>())?.Capabilities);
        services.AddSingleton<AccountChanges>();
        services.AddSingleton<OwnerRecovery>();

        services.AddSessionKeys(dataDirectory, seal);

        // People carry a session cookie, systems a key; each request is sent
        // to whichever of the two it presents.
        services.AddAuthentication(EitherScheme)
            .AddPolicyScheme(EitherScheme, EitherScheme, options => options.ForwardDefaultSelector = context =>
                ApiKeyHandler.Presents(context.Request) ? ApiKeyHandler.SchemeName : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyHandler.SchemeName, null)
            .AddCookie(options =>
            {
                options.Cookie.Name = "DataRelay.Session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = IdleTimeout;
                options.SlidingExpiration = true;

                // An API answers with a status, never with a redirect to a
                // login page the caller cannot follow.
                options.Events.OnRedirectToLogin = context => Status(context.Response, StatusCodes.Status401Unauthorized);
                options.Events.OnRedirectToAccessDenied = context => Status(context.Response, StatusCodes.Status403Forbidden);
                options.Events.OnValidatePrincipal = ValidateAsync;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    context.ShouldRenew &= context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AskedByThePageItself>() is null;
                    return Task.CompletedTask;
                };
            });

        services.AddAuthorization(options =>
        {
            foreach (Capability capability in Enum.GetValues<Capability>())
            {
                options.AddPolicy(capability.ToString(), policy => policy
                    .RequireAuthenticatedUser()
                    .RequireClaim(StudioClaims.Capability, capability.ToString()));
            }
        });

        return services;
    }

    public static Task SignInAsync(HttpContext context, UserAccount user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);

        context.RequestServices.GetRequiredService<ClosedSessions>().Begins();
        string session = SessionProof.Give(context.Response);
        return context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(user, DateTimeOffset.UtcNow, session));
    }

    // Lists the session as closed, then deletes the cookie. An account that
    // has closed too many sessions still listed gets a new stamp instead,
    // which ends every session it has, this one included.
    public static async Task SignOutAsync(HttpContext context, UserStore users, ClosedSessions closed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(closed);

        if (context.User.Identity?.Name is { } name && context.User.FindFirstValue(SessionClaim) is { } session
            && closed.Close(name, session, SignedIn(context.User) + LongestSession))
        {
            await users.EndSessionsAsync(name, ct);
            closed.Forget(name);
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    // A system signed in with a key: no session, the key's id in its place.
    public static ClaimsPrincipal PrincipalFor(UserAccount user, string keyId)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(keyId);
        ClaimsPrincipal principal = Principal(user, DateTimeOffset.UtcNow, session: null, ApiKeyHandler.SchemeName);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(StudioClaims.Key, keyId));
        return principal;
    }

    private static ClaimsPrincipal Principal(
        UserAccount user, DateTimeOffset signedIn, string? session, string scheme = CookieAuthenticationDefaults.AuthenticationScheme)
    {
        // NameIdentifier is what SignalR compares to tell that a channel's
        // requests come from one account; without it every claim is compared,
        // and the moment a key signed in differs from one request to the next.
        List<Claim> claims =
        [
            new(ClaimTypes.Name, user.Name),
            new(ClaimTypes.NameIdentifier, user.Name),
            new(StampClaim, user.Stamp),
            new(SignedInClaim, signedIn.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            .. user.Capabilities.Select(capability => new Claim(StudioClaims.Capability, capability.ToString()))
        ];
        if (session is not null)
        {
            claims.Add(new Claim(SessionClaim, session));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
    }

    // The account a principal still stands for, or null once it does not: the
    // account is gone, or a key it signed in with was revoked, or, for a
    // session, what decides access changed, the session has lasted too long, or
    // it was signed out of. Checked on every request, and for as long as a live
    // channel it opened stays open.
    public static UserAccount? StillValid(ClaimsPrincipal principal, UserStore users, ClosedSessions closed)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(closed);

        UserAccount? user = principal.Identity?.Name is { } name ? users.Find(name) : null;
        if (user is null)
        {
            return null;
        }

        if (principal.FindFirstValue(StudioClaims.Key) is { } keyId)
        {
            return user.Keys?.Any(key => key.Id == keyId) == true ? user : null;
        }

        // A session begun well after now was opened while the clock ran ahead:
        // nothing says how old it is, nor whether it was closed since.
        DateTimeOffset signedIn = SignedIn(principal);
        TimeSpan age = DateTimeOffset.UtcNow - signedIn;
        return principal.FindFirstValue(StampClaim) == user.Stamp
            && age >= -ClockSteps
            && age <= LongestSession
            && principal.FindFirstValue(SessionClaim) is { } session
            && !closed.IsClosed(session, signedIn)
            ? user
            : null;
    }

    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        // The cookie stays: a page of another port sends requests with it too,
        // and deleting it would let that page sign the person out.
        if (!SessionProof.StandsBehind(context.HttpContext, context.Principal?.FindFirstValue(SessionClaim)))
        {
            context.RejectPrincipal();
            return;
        }

        UserStore users = context.HttpContext.RequestServices.GetRequiredService<UserStore>();
        ClosedSessions closed = context.HttpContext.RequestServices.GetRequiredService<ClosedSessions>();
        if (context.Principal is not { } principal || StillValid(principal, users, closed) is not { } user)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.ReplacePrincipal(Principal(user, SignedIn(principal), principal.FindFirstValue(SessionClaim)));
    }

    private static DateTimeOffset SignedIn(ClaimsPrincipal principal)
    {
        return long.TryParse(principal.FindFirstValue(SignedInClaim), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.MinValue;
    }

    private static Task Status(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
