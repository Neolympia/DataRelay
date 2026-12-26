import { describe, expect, it } from "vitest";
import type { Role } from "./roles";
import { keySlotMark, type Account } from "./users";

const person = (role: Role, keySlot: boolean | null): Account => ({
  name: "ada",
  role,
  grants: [],
  service: false,
  managed: true,
  roles: [],
  keys: null,
  keySlot,
});

describe("keySlotMark", () => {
  // Rule: the mark follows what the server says of each person: true, their
  // password unlocks the data key, whatever their role; false, it will from
  // their next sign-in (the server says so only of whoever holds a slot); null,
  // nothing, for anybody else and everybody while the passwords are off.
  // Risk: an administrator who believes their password protects the restart
  // when it does not, or a page that decides for itself who gets a slot and
  // tells it otherwise than the terminal.
  it("marks who unlocks the key and who will, and nobody else", () => {
    expect(keySlotMark(person("Administrator", true))).toBe("users.keySlot");
    expect(keySlotMark(person("Observer", true))).toBe("users.keySlot");
    expect(keySlotMark(person("Owner", false))).toBe("users.keySlotComing");
    expect(keySlotMark(person("Administrator", null))).toBeNull();
    expect(keySlotMark({ name: "svc", role: "Administrator", grants: [], service: true, managed: true, roles: [], keys: [], keySlot: null })).toBeNull();
  });
});
