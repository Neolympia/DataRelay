import { describe, expect, it } from "vitest";
import { formOf, typedIn } from "./connectionForm";
import type { Database } from "./databases";

const providers = [{ name: "SqlServer", label: "piece.sqlServer" }];
const parts = { server: "sql01", database: "Plant", login: null, trustCertificate: false };
const kept = (holdsMore: boolean): Database => ({ name: "Db", state: "Sealed", provider: "SqlServer", connection: { parts, holdsMore }, stations: [] });

describe("connectionForm", () => {
  // A connection with more than the fields show opens as a string to write
  // again, one the fields hold whole opens on them. Risk: a timeout or a
  // failover partner lost by whoever only meant to look.
  it("opens on the way of entering that loses nothing", () => {
    expect(formOf(kept(true), providers).entry).toBe("value");
    expect(formOf(kept(false), providers).entry).toBe("fields");
  });

  // Nothing is sent while a part it needs is missing, blanks around a name are
  // dropped, and a password is sent as typed. Risk: a refusal for what the page
  // could see, or a password changed without a word.
  it("sends only a whole connection", () => {
    const form = { ...formOf(kept(false), providers), withLogin: true, login: " writer " };
    expect(typedIn(form)).toBeNull();
    expect(typedIn({ ...form, password: " s " })).toEqual({ provider: "SqlServer", ...parts, login: "writer", password: " s " });
    expect(typedIn({ ...form, password: "s", database: " " })).toBeNull();
    expect(typedIn({ ...form, entry: "value" })).toBeNull();
  });
});
