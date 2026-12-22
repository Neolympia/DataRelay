using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// The way back in when no owner remembers their password: somebody else's is
// set by whoever manages them, but nobody is above an owner. Asked for over
// the local channel alone, which opens only to the account DataRelay runs as
// and the system's administrators, so it asks for no other proof: they could
// already delete the accounts' file and be offered the first account of an
// empty installation, and this keeps the accounts and leaves a trace instead.
// Only for an owner there already: it makes no account and changes no role.
public sealed partial class OwnerRecovery(UserStore users, IAdministratorSlots slots, SignInThrottle throttle, ILogger<OwnerRecovery> logger)
{
    // The owner's slot of the data key is written anew under the password
    // rather than taken away, as when somebody else sets one: it may be the
    // last, and an installation with one owner is the very one to recover.
    // The wrong passwords counted against the name are forgotten, since
    // whoever comes here has most likely just typed them.
    public Task<Reply> RunAsync(string? name, string? password, AuditActor by, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            UserAccount owner = users.OwnerOrRefuse(name ?? string.Empty);
            UserStore.PasswordOrRefuse(password);
            Reply reply = await slots.RewriteAroundAsync(owner.Name, new Secret(password), async () =>
            {
                await users.RecoverOwnerAsync(owner.Name, password, by, ct);
                return Reply.Done;
            }, ct);
            if (!reply.Failed)
            {
                PasswordCheck.Forgive(throttle, owner.Name);
                Log.Recovered(logger);
            }

            return reply;
        });

    private static partial class Log
    {
        // No name: the aliases hide the plant's names, not people's.
        [LoggerMessage(6203, LogLevel.Warning, "An owner's password was set from a terminal on this computer, without signing in: the audit log says whose, and which system account did it.")]
        public static partial void Recovered(ILogger logger);
    }
}
