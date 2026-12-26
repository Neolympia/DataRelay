using System.Security.Claims;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Audit;

// One line of the log, in the order its fields are written. Previous is the
// hash of the entry before, which is what chains the log together; Sequence
// numbers every entry ever written, so a gap stays visible even across the
// monthly files.
public sealed record AuditEntry(
    long Sequence,
    DateTimeOffset Time,
    AuditAction Action,
    AuditActor Actor,
    string? Target,
    string? Reason,
    IReadOnlyList<AuditChange>? Changes,
    string? Detail,
    long? Refers,
    string Previous);

// What a caller has to say about a change; the log adds where it goes in the
// chain and when.
public sealed record AuditRecord(
    AuditAction Action,
    AuditActor Actor,
    string? Target = null,
    string? Reason = null,
    IReadOnlyList<AuditChange>? Changes = null,
    string? Detail = null,
    long? Refers = null);

// Who did it and from where. Via says how they proved it - a session, one of
// a service's keys, the same key used through the MCP server by an AI - or
// that they did not, as with a failed sign-in, where
// Name is only the name that was typed. DataRelay itself is the actor of what
// it notes on its own, with no request behind it. Starting over is done by
// nobody signed in, since no account can be read: from the page, with the code
// from the data folder, or from a terminal over the local channel, whose
// Address names the system's account at its other end; and so is an owner's
// password recovered, from that terminal alone.
public sealed record AuditActor(string? Name, string Via, string? Address)
{
    public const string Session = "session";
    public const string Password = "password";
    public const string Setup = "setup";
    public const string Nobody = "none";
    public const string DataRelay = "dataRelay";
    public const string StartOverCode = "startOverCode";
    public const string Terminal = "terminal";

    public static string Key(string id) => $"key:{id}";

    private static string Mcp(string id) => $"mcp:{id}";

    // A person signed in with their own account, never a service's key. A
    // method, since a property would be written into the log with the entry.
    public bool IsSignedIn() => Via == Session;

    // Somebody proving who they are with this very request, before any
    // session exists: signing in, creating the first account.
    public static AuditActor Of(HttpContext context, string name, string via)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new AuditActor(name, via, ThisComputer.Origin(context));
    }

    // The address is the one the connection came from, the client's own when
    // a declared proxy passed it on, or the local channel with the account at
    // its other end (ThisComputer.Origin); an undeclared proxy's word is not
    // taken, so a forged header never ends up in the log as fact.
    public static AuditActor Of(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ClaimsPrincipal user = context.User;
        string via = user.Identity?.IsAuthenticated != true
            ? Nobody
            : user.FindFirstValue(StudioClaims.Key) is not { } key ? Session
            : context.Request.Path.StartsWithSegments(McpRoute.Path) ? Mcp(key)
            : Key(key);

        return new AuditActor(user.Identity?.Name, via, ThisComputer.Origin(context));
    }
}

// An entry as the log hands it to a reader. Intact is whether its text is
// still the one its hash was taken over; whether it follows the one before
// is for the verification, which walks the whole chain.
public sealed record AuditFound(AuditEntry Entry, bool Intact);

// A value before and after. Either side is null when there was nothing:
// a field added, a station file deleted.
public sealed record AuditChange(string Field, string? Before, string? After);
