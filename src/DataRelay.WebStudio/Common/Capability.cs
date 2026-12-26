namespace DataRelay.WebStudio.Common;

// What an endpoint asks for. Code checks capabilities, never roles: a role is
// only a named bundle of these, so giving a role one more power is a change
// to RoleCapabilities and nowhere else. The names are not stored anywhere;
// they travel to the page, which hides what the user cannot do.
public enum Capability
{
    ViewState,
    ViewConfiguration,
    EditConfiguration,
    ApplyConfiguration,

    // Let a saved file somebody else wrote go online, where that takes two
    // people. Applying it is ApplyConfiguration still.
    ApproveStations,
    OperateStations,
    ManageCertificates,
    ManageUsers,

    // Write a key copy: whoever holds it and its password, with a snapshot or
    // the data folder, can read every account, credential and station, act as
    // this DataRelay towards the PLCs and the browsers, and seal a snapshot
    // of their own making, accounts included.
    ManageKeyCopy,

    // Keep the data key under the administrators' passwords, or take it out
    // from under them: on, the plant stays stopped after a restart until one
    // of them unlocks it; off, a stolen disk opens wherever DPAPI does.
    ManageKeyPasswords,

    // Take a snapshot of the data folder. The file holds every account and
    // credential, sealed with the data key, which it never holds.
    TakeSnapshots,

    // Restore a snapshot, or discard one waiting to be restored. A restore
    // replaces the credentials and the accounts below whoever asked for it
    // with those of the snapshot, so it goes with managing users.
    RestoreSnapshots,

    // Set the credentials stations connect to their database with: the value
    // decides which database the line writes to, so it goes with editing the
    // plant.
    ManageCredentials,
    ReadAudit,

    // Whether the audit log is being copied off this machine, which is what
    // tells an auditor how far to trust it, and where the copy goes.
    ViewAuditCopy,
    ManageAuditCopy,

    // Decide whether a saved file needs a second person before it is applied.
    ManageFourEyes,

    // Read pasted process logs with each alias's value beside it: the names
    // of the plant the aliases kept out of the logs, stations, PLCs and SQL
    // servers among them, even to a reader who may not see the configuration.
    TranslateLogs
}
