namespace DataRelay.WebStudio.Access;

// A power given to one account on top of its role, to somebody whose role
// does not hold it: a snapshot taken by the operator on the night shift, say.
// Each goes no lower than a role of its own (RoleHierarchy). The names are
// written to the users file, so they never change.
public enum Grant
{
    TakeSnapshots,
    ManageCertificates,
    TranslateLogs,
    ApproveStations
}
