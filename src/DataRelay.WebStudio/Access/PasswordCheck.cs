using System.Globalization;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// A password checked the way it has to be wherever one is asked for: not at
// all while the address or name is locked, counted when wrong, and answered
// with the lock by the very attempt that brings it on. Signing in and
// changing your own password both go through here, since the current
// password can be guessed at either.
//
// Every wrong password goes into the audit log, and so does the lock it
// brings on: with the account it was for, or with none when no account has
// the name, since what somebody typed there may be their password. Attempts
// made while locked are neither checked nor recorded, and where a new name or
// address is a new count the checks slow down (SignInPace): somebody hammering
// at the sign-in does not fill the disk with entries.
public static class PasswordCheck
{
    public static async Task<(UserAccount? User, IResult? Refusal)> VerifyAsync(
        UserStore users,
        SignInThrottle throttle,
        AuditLog audit,
        HttpContext context,
        string name,
        string password,
        int wrongStatus)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(context);

        string typed = AsTyped(name);
        string? address = CountedOrigin(context, typed);
        if (await throttle.EnterAsync(address, typed, context.RequestAborted) is { } wait)
        {
            return (null, Locked(wait));
        }

        try
        {
            if (await HashingTurns.OfThisComputer.RunAsync(() => users.SignIn(name, password), context.RequestAborted) is { } user)
            {
                throttle.Succeeded(address, typed);
                return (user, null);
            }

            throttle.Failed(address, typed);
        }
        finally
        {
            throttle.Leave(address, typed);
        }

        AuditActor actor = AuditActor.Of(context);
        string? account = users.Find(name)?.Name;
        await audit.RecordAsync(new AuditRecord(AuditAction.WrongPassword, actor, account), CancellationToken.None);

        if (throttle.LockedFor(address, typed) is { } locked)
        {
            await audit.RecordAsync(new AuditRecord(AuditAction.LockedOut, actor, account, Detail: Refusal.WaitSeconds(locked).ToString(CultureInfo.InvariantCulture)), CancellationToken.None);
            return (null, Locked(locked));
        }

        // The same words whether the name or the password was wrong.
        return (null, new Refusal("access.wrongCredentials", "Wrong name or password.").As(wrongStatus));
    }

    // Over loopback every account of this computer comes from the same
    // address, so there the name is part of the origin: one local user's wrong
    // passwords, for however many names, do not shut the page for the others,
    // as on the local channel, where each system account is an origin of its
    // own. The name's own count still holds the guesser who moves from name to
    // name. A request a proxy marked as forwarded is not local and keeps the
    // shared count, since an undeclared proxy on this computer carries the
    // whole network.
    private static string? CountedOrigin(HttpContext context, string typed)
    {
        return ThisComputer.Asked(context) && !ThisComputer.OverChannel(context)
            ? SignInThrottle.OverLoopback(typed)
            : ThisComputer.Origin(context);
    }

    // Whoever has just set this name's password here has signed in from here
    // as much as if they had typed it once more.
    public static void SignedInFrom(SignInThrottle throttle, HttpContext context, string name)
    {
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(context);
        string typed = AsTyped(name);
        throttle.Succeeded(CountedOrigin(context, typed), typed);
    }

    // The wrong passwords typed for a name forgotten, those of this
    // computer's page included, which are counted apart. An address on the
    // network stays shut: others may be guessing from it.
    public static void Forgive(SignInThrottle throttle, string name)
    {
        ArgumentNullException.ThrowIfNull(throttle);
        throttle.Forgive(SignInThrottle.OverLoopback(name), name);
    }

    // Anyone can type a name of any length, and the lock file keeps what it is
    // given. No account's name is longer than MaxLength, so past it the name is
    // cut, and the mark makes it one character longer than any account's: it
    // can never pass for a real one.
    // It is folded first, as the accounts are looked up, or one name written
    // in several ways would have a lock for each.
    private static string AsTyped(string name)
    {
        string folded = AccountName.Folded(name);
        return folded.Length <= AccountName.MaxLength ? folded : string.Concat(folded.AsSpan(0, AccountName.MaxLength), "…");
    }

    // The wait goes out in seconds, so the page can count it down rather
    // than show a figure that is already wrong a minute later.
    private static IResult Locked(TimeSpan wait)
    {
        int seconds = Refusal.WaitSeconds(wait);
        return Refusal.TooManyAttempts("access.lockedOut", $"Too many wrong attempts; try again in {seconds} seconds.", wait);
    }
}
