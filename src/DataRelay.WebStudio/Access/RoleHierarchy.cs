using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// Who may manage whom, and what may be given: every change one account makes
// to another asks here, whatever asked for it, so no way through - the page,
// the terminal, an MCP tool, a grant or a service account - lets anybody
// climb. An owner's recovery alone does not, since no account makes it
// (OwnerRecovery).
// Somebody who manages accounts manages only those below them, never a peer,
// anybody above or themselves, and gives only roles below their own; the
// grants are powers every role that manages accounts holds, so whoever may
// give one holds it. Owners are the one exception: they manage one another,
// so an owner who leaves or forgets their password is replaced by another.
// The auditor, off the ladder, is managed by owners alone, so the people the
// audit log checks do not choose who reads it.
public static class RoleHierarchy
{
    private static readonly Dictionary<Grant, Role> Lowest = new()
    {
        [Grant.TakeSnapshots] = Role.Operator,
        [Grant.ManageCertificates] = Role.Operator,
        [Grant.TranslateLogs] = Role.Observer,
        [Grant.ApproveStations] = Role.Observer
    };

    public static bool Manages(UserAccount actor, UserAccount target)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(target);
        return !actor.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase) && MayGive(actor, target.Role);
    }

    public static bool MayGive(UserAccount actor, Role role)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return Gives(actor.Role, role);
    }

    // An account keeps to the roles whose accounts everybody who managed it
    // still manages: whoever manages an account may have set its password or
    // hold its keys, so raised out of their reach it would carry their way in
    // up with it. An administrator, an owner or an auditor made out of an
    // account below them is therefore a new account.
    public static bool MayBecome(Role held, Role role) =>
        Enum.GetValues<Role>().All(manager => !Gives(manager, held) || Gives(manager, role));

    // The roles the actor may give an account that is already there, its own
    // included; none when they do not manage it.
    public static IReadOnlyList<Role> RolesFor(UserAccount actor, UserAccount target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Manages(actor, target)
            ? [.. Enum.GetValues<Role>().Where(role => MayGive(actor, role) && MayBecome(target.Role, role) && (!target.IsService || FitsService(role)))]
            : [];
    }

    // Every role the actor may give, in the ladder's order, the auditor last,
    // each with the grants that fit it and add to it: the same rules as the
    // checks above, told to the page and the terminal before they ask.
    public static IReadOnlyList<OfferedRole> Offer(UserAccount actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return
        [
            .. Enum.GetValues<Role>().Where(role => MayGive(actor, role)).Select(role => new OfferedRole(
                role,
                [.. Enum.GetValues<Grant>().Where(grant => Fits(role, grant) && RoleCapabilities.Adds(role, grant))],
                FitsService(role)))
        ];
    }

    // A restore brings back from the snapshot only the accounts whose role
    // its restorer may give, and keeps the others as they are now: an
    // administrator's restore neither brings back an owner, an administrator
    // or an auditor of before, nor takes away or changes those of now.
    public static bool Restores(Role restorer, Role account) => Gives(restorer, account);

    public static bool RestoresEveryone(Role restorer) => Enum.GetValues<Role>().All(role => Gives(restorer, role));

    // A grant goes only to a role on the ladder at or above its own lowest:
    // a certificate trusted by somebody who cannot even run a station would
    // be a power with nothing around it.
    public static bool Fits(Role role, Grant grant) => Step(role) >= Step(Lowest[grant]);

    // A service account is at most an administrator, so an AI working
    // through the MCP server can still manage accounts below it, and only an
    // owner makes one that does; never an owner, the one role that answers
    // for the installation. It may be an auditor, a system reading the audit
    // log.
    public static bool FitsService(Role role) => role == Role.Auditor || Step(role) <= Step(Role.Administrator);

    // Whether an account as a file holds it keeps these rules: the grants fit
    // its role, and a service its limit.
    public static bool Admits(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Enum.IsDefined(account.Role)
            && account.Grants.All(grant => Enum.IsDefined(grant) && Fits(account.Role, grant))
            && (!account.IsService || FitsService(account.Role));
    }

    // The grants hold no power to manage accounts, so the role alone decides.
    private static bool Gives(Role actor, Role role) =>
        RoleCapabilities.Of(actor, []).Contains(Capability.ManageUsers) && (actor == Role.Owner || Step(actor) > Step(role));

    // The step of a role on the ladder, its place in the enum; none for the
    // auditor, so every comparison with it is false.
    private static int? Step(Role role) => role == Role.Auditor ? null : (int)role;
}
