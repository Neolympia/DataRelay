using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.StartOver;

// What the studio answers while the data key will not open. Nothing can be
// read, accounts included, so nobody can sign in: the page says what happened
// and, with the code from the data folder, puts the key back from a key copy
// or starts over; a command does the same over the local channel. Only the
// local port and the channel listen meanwhile.
public static partial class LostKeyEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The page asks this first, whatever it then shows.
        app.MapGet("/api/access", (LostKey lost) => Results.Ok(new { setupRequired = false, user = (object?)null, lostKey = lost.View() }));

        RouteGroupBuilder changes = app.MapGroup("/api/lost-key");
        changes.MapPost("/start-over", StartOverAsync)
            .TakesASmallBody();
        changes.MapPost("/restore", PutBackAsync)
            .WithMetadata(new RequestSizeLimitAttribute(KeyCopyEndpoints.MaxBodyBytes));
    }

    // A class, not a record: a record prints its fields, and this holds a
    // password.
    public sealed class RestoreRequest
    {
        public string? Code { get; init; }

        // The key copy, in base64.
        public string? File { get; init; }

        public string? Password { get; init; }
    }

    // The code is checked before the copy is read, so the page is no way to
    // try passwords on a copy. The copy's key has to open what is on the disk
    // before anything changes; the engine's keys and the HTTPS certificate
    // open under passwords drawn from it, so they open again with it. Also
    // the way out of a key locked under passwords nobody remembers.
    public static async Task<IResult> PutBackAsync(RestoreRequest body, HttpContext context, LostKey lost, AuditLog audit, ILogger<LostKey> logger)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lost);
        ArgumentNullException.ThrowIfNull(audit);

        // Before the turn, so whoever lacks the code cannot keep it from who
        // has it; and again under it, so a start over that ends meanwhile is
        // seen.
        if (WhyNot(context, lost, body.Code, lost.CanPutBack) is { } early)
        {
            return early;
        }

        using IDisposable? turn = lost.TryTakeTurn();
        if (turn is null)
        {
            return KeyCopyEndpoints.Busy();
        }

        if (WhyNot(context, lost, body.Code, lost.CanPutBack) is { } refused)
        {
            return refused;
        }

        byte[]? file = CopyRequest.FileFrom(body.File);
        if (file is null)
        {
            return KeyCopyEndpoints.Refused(PasswordFileRefusal.Damaged);
        }

        if (string.IsNullOrEmpty(body.Password))
        {
            return KeyCopyEndpoints.Refused(PasswordFileRefusal.PasswordMismatch);
        }

        byte[] key;
        try
        {
            key = lost.CopyFile.Read(file, new Secret(body.Password));
        }
        catch (PasswordFileException e)
        {
            return KeyCopyEndpoints.Refused(e.Refusal);
        }

        try
        {
            KeyReplaced? putBack = await lost.PutBackAsync(key, audit, Actor(context));
            if (putBack is null)
            {
                return new Refusal("lostKey.otherKey", StartingOver.OtherKey).As(StatusCodes.Status400BadRequest);
            }

            if (putBack.NotRecorded is { } why)
            {
                Log.NotRecorded(logger, why);
            }

            return TypedResults.Ok(putBack);
        }
        // From the key opening again meanwhile.
        catch (InvalidOperationException e)
        {
            return lost.CanPutBack ? NotPutBack(e) : NotLost();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return NotPutBack(e);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static IResult NotPutBack(Exception e) =>
        new Refusal("lostKey.notPutBack", $"The key could not be put in place ({e.Message}).")
            .As(StatusCodes.Status500InternalServerError);

    // Null when the request may go on: what protects the key can be read, the
    // key is still in the state the request needs, and whoever asks proved
    // they may (WrongCode).
    private static IResult? WhyNot(HttpContext context, LostKey lost, string? code, bool stateAllows)
    {
        if (lost.Seal.KeeperUnreachable is { } unreachable)
        {
            return new Refusal("lostKey.handOverAgain", $"{StartingOver.HandOverAgain} ({unreachable})")
                .As(StatusCodes.Status409Conflict);
        }

        if (!stateAllows)
        {
            return NotLost();
        }

        return WrongCode(context, lost, code);
    }

    // Null when whoever asks on a page served while the key is not there to
    // use proved they may: the code is the one in the file, or the request
    // came over the local channel. The code is there because every account
    // signed in to this computer reaches loopback, and anyone on the network
    // where the pages answer there; the channel opens only to DataRelay's own
    // account and the system's administrators, the very ones who can read the
    // code's file, so from there it would prove nothing more.
    public static IResult? WrongCode(HttpContext context, LostKey lost, string? code)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lost);
        return ThisComputer.OverChannel(context) || lost.Code.Matches(code)
            ? null
            : new Refusal("lostKey.wrongCode", $"The code is not the one in {lost.Code.Location}.")
                .As(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> StartOverAsync(StartOverRequest body, HttpContext context, LostKey lost, AuditLog audit, ILogger<LostKey> logger)
    {
        // Asked before the turn and again under it, as in PutBackAsync.
        if (WhyNot(context, lost, body.Code, lost.View().Lost) is { } early)
        {
            return early;
        }

        // A restore under way would find what it opens moved aside.
        using IDisposable? turn = lost.TryTakeTurn();
        if (turn is null)
        {
            return KeyCopyEndpoints.Busy();
        }

        if (WhyNot(context, lost, body.Code, lost.View().Lost) is { } refused)
        {
            return refused;
        }

        try
        {
            KeyReplaced setAside = await StartingOver.RunAsync(
                lost.Seal, lost.DataDirectory, audit, Actor(context), lost.Clock);
            if (setAside.NotRecorded is { } why)
            {
                Log.StartOverNotRecorded(logger, why);
            }

            return TypedResults.Ok(setAside);
        }
        catch (InvalidOperationException)
        {
            return NotLost();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Refusal("lostKey.notMoved", $"{StartingOver.NotMoved} ({e.Message})")
                .As(StatusCodes.Status500InternalServerError);
        }
    }

    // Nobody can sign in while the key will not open: whoever acts proved it
    // with the code, or by reaching the channel.
    private static AuditActor Actor(HttpContext context) =>
        new(null, ThisComputer.OverChannel(context) ? AuditActor.Terminal : AuditActor.StartOverCode, ThisComputer.Origin(context));

    private static IResult NotLost() => new Refusal("lostKey.notLost", StartingOver.NotLost).As(StatusCodes.Status409Conflict);

    public sealed record StartOverRequest(string? Code);

    private static partial class Log
    {
        [LoggerMessage(6201, LogLevel.Error, "A key copy's key was put back, but the audit log could not record it: {Reason}")]
        public static partial void NotRecorded(ILogger logger, string reason);

        [LoggerMessage(6202, LogLevel.Error, "Everything kept under the data key was set aside to start over, but the audit log could not record it: {Reason}")]
        public static partial void StartOverNotRecorded(ILogger logger, string reason);
    }
}
