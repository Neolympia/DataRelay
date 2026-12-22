namespace DataRelay.WebStudio.Access;

// A role somebody may give, with the grants that add something to it and
// whether a service account may hold it: what the page offers in its choice,
// so it offers nothing the server would refuse.
public sealed record OfferedRole(Role Role, IReadOnlyList<Grant> Grants, bool Service);
