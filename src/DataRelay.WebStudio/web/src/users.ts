import { read, send } from "./access";
import type { Grant, Role } from "./roles";

export type ApiKeyInfo = { id: string; label: string; created: string };

export type Account = {
  name: string;
  role: Role;
  grants: Grant[];
  service: boolean;
  // Whether the signed-in person may change this account, as the server says: never their
  // own, a peer's or one above them.
  managed: boolean;
  // The roles the signed-in person may give this account, as the server says: fewer than
  // a new account's, since one below the administrators never climbs to them.
  roles: Role[];
  keys: ApiKeyInfo[] | null;
  // While the data key is under passwords: whether this person's password
  // unlocks it at a restart. Null while the passwords are off, and always for
  // a service account.
  keySlot: boolean | null;
};

// What the account's row and window say about the data key: that this person unlocks it,
// or that they will from their next sign-in, as the server tells (false only
// for whoever holds a slot and has not signed in since). Nothing for anybody else, or
// while the key is not under passwords.
export function keySlotMark(account: Account): "users.keySlot" | "users.keySlotComing" | null {
  if (account.keySlot === null) {
    return null;
  }
  return account.keySlot ? "users.keySlot" : "users.keySlotComing";
}

export type NewKey = ApiKeyInfo & { key: string };

export function listAccounts(): Promise<Account[] | null> {
  return read<Account[]>("/api/users");
}

const path = (name: string) => `/api/users/${encodeURIComponent(name)}`;

export const accounts = {
  createPerson: (name: string, password: string, role: Role, grants: Grant[]) => send("/api/users", { name, password, role, grants }),
  createService: (name: string, role: Role, grants: Grant[]) => send("/api/users/services", { name, role, grants }),
  setAccess: (name: string, role: Role, grants: Grant[]) => send(`${path(name)}/access`, { role, grants }, "PUT"),
  setPassword: (name: string, password: string) => send(`${path(name)}/password`, { password }),
  remove: (name: string) => send(path(name), undefined, "DELETE"),
  createKey: (name: string, label: string) => send<NewKey>(`${path(name)}/keys`, { label }),
  revokeKey: (name: string, id: string) => send(`${path(name)}/keys/${encodeURIComponent(id)}`, undefined, "DELETE"),
};
