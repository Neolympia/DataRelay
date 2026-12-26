namespace DataRelay.WebStudio.Access;

// An account as the studio shows it: its name, its role and grants, whether it is a
// service, whether whoever asks manages it and, for a service, its keys by id and
// label. Never a password hash, nor a key.
public static class AccountViews
{
    // keySlot says, while the data key is under passwords, whether each
    // person's password unlocks it: true when it does, false for somebody
    // who holds a slot and gets it at their next sign-in, null for anybody
    // else, a service included, and for everybody while the passwords are
    // off. managed says whether the viewer may change the account
    // (RoleHierarchy.Manages), false when the viewer is gone, and roles which
    // roles they may give it. All said here, so the page and the terminal
    // show the same.
    public static IReadOnlyList<object> List(UserStore users, IAdministratorSlots slots, string? viewer)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(slots);
        IReadOnlyList<UserAccount> all = [.. users.All.OrderBy(user => user.Name, StringComparer.OrdinalIgnoreCase)];
        IReadOnlySet<string>? holders = slots.HoldersAmong(all.Where(user => !user.IsService).Select(user => user.Name));
        UserAccount? asking = viewer is null ? null : users.Find(viewer);
        return [.. all.Select(user => Describe(user, asking, holders))];
    }

    // One account as the list shows it, keySlot and managed included: the
    // answer to a change says what the list would say after it.
    public static object Describe(UserAccount user, UserStore users, IAdministratorSlots slots, string? viewer)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(slots);
        return Describe(user, viewer is null ? null : users.Find(viewer), user.IsService ? null : slots.HoldersAmong([user.Name]));
    }

    // holders is null when the passwords are off, or their file cannot be
    // read.
    private static object Describe(UserAccount user, UserAccount? viewer, IReadOnlySet<string>? holders) =>
        new
        {
            name = user.Name,
            role = user.Role,
            grants = user.Grants,
            service = user.IsService,
            managed = viewer is not null && RoleHierarchy.Manages(viewer, user),
            roles = viewer is null ? [] : RoleHierarchy.RolesFor(viewer, user),
            keys = user.IsService
                ? (user.Keys ?? []).Select(key => new { id = key.Id, label = key.Label, created = key.Created })
                : null,
            keySlot = holders is null || user.IsService ? null
                : holders.Contains(user.Name) ? true
                : user.HoldsKeySlot ? false
                : (bool?)null
        };
}
