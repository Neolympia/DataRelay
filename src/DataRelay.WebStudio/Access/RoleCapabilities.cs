using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// What each role and each grant allows. Each step of the ladder adds to the
// one below: whoever is called at night to get a line going again - the
// maintainer - cannot change what the line does, and only from the
// administrator up are the accounts, the data key and the restores in reach.
// The auditor reads the audit log, whether it is copied elsewhere and process
// logs with their aliases told back, and nothing of the plant; administrators
// and owners read the same. Where the log is copied to is the owner's alone:
// an administrator must not stop the copy the auditor checks them against. So
// is whether a station's change takes two people, or one of the two could do
// without the other; and so is the key copy, which opens the accounts above
// an administrator's and seals a snapshot that changes them.
public static class RoleCapabilities
{
    private static readonly Capability[] Observer = [Capability.ViewState, Capability.ViewConfiguration];
    private static readonly Capability[] Operator = [.. Observer, Capability.OperateStations];
    private static readonly Capability[] Maintainer = [.. Operator, Capability.ManageCertificates, Capability.TakeSnapshots];

    private static readonly Capability[] Integrator =
        [.. Maintainer, Capability.EditConfiguration, Capability.ApplyConfiguration, Capability.ApproveStations, Capability.ManageCredentials];

    private static readonly Capability[] Auditor = [Capability.ReadAudit, Capability.ViewAuditCopy, Capability.TranslateLogs];

    private static readonly Capability[] Administrator =
    [
        .. Integrator, .. Auditor, Capability.ManageUsers, Capability.ManageKeyPasswords, Capability.RestoreSnapshots
    ];

    private static readonly Capability[] Owner = [.. Administrator, Capability.ManageKeyCopy, Capability.ManageAuditCopy, Capability.ManageFourEyes];

    private static readonly Dictionary<Role, Capability[]> ByRole = new()
    {
        [Role.Observer] = Observer,
        [Role.Operator] = Operator,
        [Role.Maintainer] = Maintainer,
        [Role.Integrator] = Integrator,
        [Role.Administrator] = Administrator,
        [Role.Owner] = Owner,
        [Role.Auditor] = Auditor
    };

    private static readonly Dictionary<Grant, Capability> ByGrant = new()
    {
        [Grant.TakeSnapshots] = Capability.TakeSnapshots,
        [Grant.ManageCertificates] = Capability.ManageCertificates,
        [Grant.TranslateLogs] = Capability.TranslateLogs,
        [Grant.ApproveStations] = Capability.ApproveStations
    };

    public static IReadOnlySet<Capability> Of(Role role, IEnumerable<Grant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        return new HashSet<Capability>([.. ByRole[role], .. grants.Select(Of)]);
    }

    public static Capability Of(Grant grant) => ByGrant[grant];

    // Whether a grant gives a role something it does not hold already: a
    // maintainer given TakeSnapshots would hold nothing more.
    public static bool Adds(Role role, Grant grant) => !ByRole[role].Contains(ByGrant[grant]);
}
