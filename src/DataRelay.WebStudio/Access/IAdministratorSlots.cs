using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// What an administrator's account carries along when the data key is under
// the administrators' passwords: a slot under each one's password. Declared
// here, where accounts change, and kept by whoever keeps the key, so
// accounts never depend on how the key is kept.
public interface IAdministratorSlots
{
    // Why the first account may not put the key under its password from this
    // request; null when it may.
    IResult? WhyNotHere(HttpContext context);

    // The first account's slot, the key put under passwords from the start;
    // false when the key could not be kept anew, and the account stays.
    Task<bool> TurnOnAtFirstStartAsync(UserAccount user, Secret password, AuditActor by, CancellationToken ct);

    // The names among names that hold a slot; null when the passwords are off
    // or cannot be read just now.
    IReadOnlySet<string>? HoldersAmong(IEnumerable<string> names);

    // The slot an administrator lacks, given at the one moment the password
    // is known; never refuses the sign-in.
    Task GiveAtSignInAsync(UserAccount user, Secret password, AuditActor by, CancellationToken ct);

    // Runs change with the slot of the account named taken away first, and put
    // back when change fails.
    Task<Reply> TakeAwayAroundAsync(string name, AuditActor by, Func<Task<Reply>> change, CancellationToken ct);

    // Runs change to one's own password with one's slot written anew under it
    // first, and put back when change fails.
    Task<Reply> RewriteAroundAsync(string name, Secret password, Func<Task<Reply>> change, CancellationToken ct);
}
