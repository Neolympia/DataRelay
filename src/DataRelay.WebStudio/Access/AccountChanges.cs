using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// The changes to the accounts made by whoever may manage them, for their
// routes and, all but those that take a password, their MCP tools. A role
// change to one that cannot hold a slot, a password set by somebody else and
// an account removed each take away the person's slot of the data key along
// with the change; a slot that cannot be taken refuses the change, and a
// refused change leaves the slot. Whether the change may be made at all is
// asked before the slot is touched, so nobody can have the slot of somebody
// they do not manage taken away even for a moment. A key makes no person's
// account and sets no person's password: whoever holds it could otherwise
// sign in as a second person, and approve what they saved themselves.
public sealed class AccountChanges(UserStore users, IAdministratorSlots slots)
{
    public Task<Reply> AddPersonAsync(string? name, string? password, Role? role, IReadOnlyList<Grant>? grants, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            SignedInOrRefuse(actor);
            return Reply.Ok(AccountViews.Describe(await users.AddAsync(name ?? string.Empty, password ?? string.Empty, RoleOrRefuse(role), grants ?? [], actor, ct), users, slots, actor.Name));
        });

    // A service reads the state and the configuration unless given more.
    public Task<Reply> AddServiceAsync(string? name, Role? role, IReadOnlyList<Grant>? grants, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
            Reply.Ok(AccountViews.Describe(await users.AddServiceAsync(name ?? string.Empty, role ?? Role.Observer, grants ?? [], actor, ct), users, slots, actor.Name)));

    // The only time the key is ever seen: the answer carries it, the file
    // keeps a hash.
    public Task<Reply> CreateKeyAsync(string name, string? label, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            (string key, ApiKey record) = await users.CreateKeyAsync(name, label, actor, ct);
            return Reply.Ok(new { id = record.Id, key, label = record.Label, created = record.Created });
        });

    public Task<Reply> RevokeKeyAsync(string name, string id, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            await users.RevokeKeyAsync(name, id, actor, ct);
            return Reply.Done;
        });

    public Task<Reply> SetAccessAsync(string name, Role? role, IReadOnlyList<Grant>? grants, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            Role chosen = RoleOrRefuse(role);
            users.AccessOrRefuse(name, chosen, grants ?? [], actor);
            async Task<Reply> Change() => Reply.Ok(AccountViews.Describe(await users.SetAccessAsync(name, chosen, grants ?? [], actor, ct), users, slots, actor.Name));
            return RoleCapabilities.Of(chosen, []).Contains(Capability.ManageKeyPasswords) ? await Change() : await slots.TakeAwayAroundAsync(name, actor, Change, ct);
        });

    // Setting somebody else's password ends their sessions: whoever had it
    // before, rightly or not, is out. One's own is refused here: it is
    // changed from one's own menu, with the current one typed, so a session
    // left open cannot choose the password that signs in, nor the one that
    // unlocks the data key.
    public Task<Reply> SetPasswordAsync(string name, string? password, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(async () =>
        {
            SignedInOrRefuse(actor);
            if (string.Equals(users.Find(name)?.Name, actor.Name, StringComparison.OrdinalIgnoreCase))
            {
                return Reply.No(
                    new Refusal("users.ownPasswordFromMenu", "Your own password is changed under My account, with the current one."),
                    StatusCodes.Status409Conflict);
            }

            UserStore.PasswordOrRefuse(password);
            users.ManagedOrRefuse(name, actor);
            return await slots.TakeAwayAroundAsync(name, actor, async () =>
            {
                await users.SetPasswordAsync(name, password, actor, ct);
                return Reply.Done;
            }, ct);
        });

    public Task<Reply> RemoveAsync(string name, AuditActor actor, CancellationToken ct) =>
        AccountRefusedException.ReplyAsync(() =>
        {
            users.ManagedOrRefuse(name, actor);
            return slots.TakeAwayAroundAsync(name, actor, async () =>
            {
                await users.RemoveAsync(name, actor, ct);
                return Reply.Done;
            }, ct);
        });

    private static void SignedInOrRefuse(AuditActor actor)
    {
        if (!actor.IsSignedIn())
        {
            throw new AccountRefusedException("users.byAPerson", "Only a person signed in with their own account makes a person's account or sets its password, never a key.");
        }
    }

    private static Role RoleOrRefuse(Role? role) =>
        role is { } named && Enum.IsDefined(named) ? named : throw new AccountRefusedException("users.roleRequired", "An account needs a role.");
}
