using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.StartOver;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Unlock;

// What the studio answers while the data key waits for an administrator's
// password. Nothing can be read, accounts included, so nobody signs in: with
// the code from the data folder, an administrator's name and password unlock
// the key, or a key copy puts it back for whoever forgot. Without the code,
// which the local channel does not ask for, the page tries no password:
// whoever reaches it, any account of this computer among them, could
// otherwise guess administrators' passwords, and with a wrong one every few
// minutes keep the door shut for good. Only the local port listens
// meanwhile, unless whoever installs asked for the network too (KeyPages):
// the HTTPS certificate opens under the key.
public static class UnlockEndpoints
{
    // A name and a password, many times over.
    private const int MaxBodyBytes = 4 * 1024;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The page asks this first, whatever it then shows.
        app.MapGet("/api/access", (KeyUnlock unlock, LostKey lost) => Results.Ok(new
        {
            setupRequired = false,
            user = (object?)null,
            locked = new LockedView(unlock.ShutFor() is { } wait ? Refusal.WaitSeconds(wait) : null, lost.Code.Location)
        }));

        RouteGroupBuilder changes = app.MapGroup("/api/unlock");
        changes.MapPost("", Unlock).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
        changes.MapPost("/restore", RestoreAsync).WithMetadata(new RequestSizeLimitAttribute(KeyCopyEndpoints.MaxBodyBytes));
    }

    // A class, not a record: a record prints its fields, and this holds a
    // password.
    public sealed class UnlockRequest
    {
        // From the data folder's file; not asked over the local channel.
        public string? Code { get; init; }

        public string? Name { get; init; }

        public string? Password { get; init; }
    }

    public sealed record LockedView(int? ShutForSeconds, string CodeLocation);

    // The code is checked first, so a wrong one is not counted as a wrong
    // answer and shuts no door.
    private static IResult Unlock(UnlockRequest body, KeyUnlock unlock, LostKey lost, HttpContext context)
    {
        if (LostKeyEndpoints.WrongCode(context, lost, body.Code) is { } refused)
        {
            return refused;
        }

        UnlockWay way = ThisComputer.OverChannel(context) ? UnlockWay.Channel : UnlockWay.Page;
        return Answer(unlock.TryUnlock(body.Name, string.IsNullOrEmpty(body.Password) ? null : new Secret(body.Password), way), unlock);
    }

    // The same answers wherever an unlock is tried, each code written out
    // whole, so a search for a text of the page finds what sends it.
    public static IResult Answer(UnlockOutcome outcome, KeyUnlock unlock)
    {
        ArgumentNullException.ThrowIfNull(unlock);
        return outcome switch
        {
            UnlockOutcome.Unlocked => Results.Ok(),
            UnlockOutcome.Refused => new Refusal("unlock.refused", "The name or the password is wrong, or that administrator has no slot yet.")
                .As(StatusCodes.Status403Forbidden),
            UnlockOutcome.Shut => Refusal.TooManyAttempts(
                "unlock.shut",
                "Too many wrong answers; wait before trying again.",
                unlock.ShutFor() ?? TimeSpan.Zero),
            UnlockOutcome.Busy => new Refusal("unlock.busy", "Another answer is being checked; try again in a few seconds.")
                .As(StatusCodes.Status409Conflict),
            UnlockOutcome.AlreadyUnlocked => new Refusal("unlock.alreadyUnlocked", "The data key is unlocked already; DataRelay is starting.")
                .As(StatusCodes.Status409Conflict),
            UnlockOutcome.OutOfReach => new Refusal("unlock.outOfReach", "The data key's file cannot be read: give DataRelay's account access to it, or bring its drive back.")
                .As(StatusCodes.Status503ServiceUnavailable),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };
    }

    // The copy's key goes back under the system's protection, so the start
    // goes on as after a password, and the next one needs nobody; also when
    // something after the key went back failed, or the start would wait for
    // a password no slot holds any more. Only an answer that says so means
    // the log holds the entry; after any other, a refusal given while somebody
    // else's copy goes back included, the start writes one.
    private static async Task<IResult> RestoreAsync(LostKeyEndpoints.RestoreRequest body, HttpContext context, LostKey lost, AuditLog audit, KeyUnlock unlock, ILogger<LostKey> logger)
    {
        IResult result;
        try
        {
            result = await LostKeyEndpoints.PutBackAsync(body, context, lost, audit, logger);
        }
        catch
        {
            unlock.OpenedByKeyCopyUnrecorded();
            throw;
        }

        if (result is Ok<KeyReplaced> { Value.NotRecorded: null })
        {
            unlock.OpenedByKeyCopy();
        }
        else
        {
            unlock.OpenedByKeyCopyUnrecorded();
        }

        return result;
    }
}
