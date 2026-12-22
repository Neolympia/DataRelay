namespace DataRelay.WebStudio.Access;

// An account's role, one per account. The first six are a ladder, in this
// order, each step holding every power of the steps below it; the auditor
// stands apart, reading the audit log without seeing the plant, so that the
// people it checks do not choose who checks them. RoleHierarchy reads the
// order. The names are written to the users file, so they never change.
public enum Role
{
    Observer,
    Operator,
    Maintainer,
    Integrator,
    Administrator,
    Owner,
    Auditor
}
