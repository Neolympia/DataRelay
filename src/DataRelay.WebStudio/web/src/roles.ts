import type { Key } from "./i18n/en";

// The ladder, each role holding every power of those below it, then the auditor, apart:
// the order the users' table, the choice in a window and the person's own page show them in.
const roles = ["Observer", "Operator", "Maintainer", "Integrator", "Administrator", "Owner", "Auditor"] as const;

export type Role = (typeof roles)[number];

// Powers given to one account on top of its role.
const grants = ["TakeSnapshots", "ManageCertificates", "TranslateLogs", "ApproveStations"] as const;

export type Grant = (typeof grants)[number];

// What an account holds: one role and the grants on top of it.
export type RoleAndGrants = { role: Role; grants: Grant[] };

// A role the signed-in person may give, with the grants that add to it and whether a
// service account may hold it, as the server works it out (RoleHierarchy.Offer): the
// page offers nothing more, and decides none of it.
export type OfferedRole = { role: Role; grants: Grant[]; service: boolean };

// The role a new account starts with: the lowest offered, the one that changes least.
// The offer is never empty where an account can be made: whoever manages accounts gives
// at least the observer.
export function firstOffered(offer: OfferedRole[]): Role {
  return offer[0]?.role ?? "Observer";
}

// The roles over the installation, which manage the accounts: their emblems stand out.
export function overTheInstallation(role: Role): boolean {
  return role === "Administrator" || role === "Owner";
}

// The words a role or a grant is shown with: its name and the line on what it allows.
export const roleTexts: Record<Role, { name: Key; hint: Key }> = {
  Observer: { name: "role.Observer", hint: "roleHint.Observer" },
  Operator: { name: "role.Operator", hint: "roleHint.Operator" },
  Maintainer: { name: "role.Maintainer", hint: "roleHint.Maintainer" },
  Integrator: { name: "role.Integrator", hint: "roleHint.Integrator" },
  Administrator: { name: "role.Administrator", hint: "roleHint.Administrator" },
  Owner: { name: "role.Owner", hint: "roleHint.Owner" },
  Auditor: { name: "role.Auditor", hint: "roleHint.Auditor" },
};

export const grantTexts: Record<Grant, { name: Key; hint: Key }> = {
  TakeSnapshots: { name: "grant.TakeSnapshots", hint: "grantHint.TakeSnapshots" },
  ManageCertificates: { name: "grant.ManageCertificates", hint: "grantHint.ManageCertificates" },
  TranslateLogs: { name: "grant.TranslateLogs", hint: "grantHint.TranslateLogs" },
  ApproveStations: { name: "grant.ApproveStations", hint: "grantHint.ApproveStations" },
};

export function isRole(value: unknown): value is Role {
  return (roles as readonly unknown[]).includes(value);
}

export function isGrant(value: unknown): value is Grant {
  return (grants as readonly unknown[]).includes(value);
}
