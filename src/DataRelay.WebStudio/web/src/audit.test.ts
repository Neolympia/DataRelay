import { describe, expect, it } from "vitest";
import { auditQuery, changeField, changeValue, fileName, noFilter, viaText, wayInText } from "./audit";
import { noFieldPieces } from "./fieldPath";
import { english, translate } from "./i18n/core";
import type { Key } from "./i18n/en";

const inEnglish = (key: Key, values?: Record<string, string | number>) => translate(english, key, values);
const join = (items: string[]) => items.join(" + ");

describe("auditQuery", () => {
  // Rule: every filter the auditor filled in travels in the address, trimmed,
  // and one left empty or blank does not travel at all; times typed in the
  // browser's local time travel as instants, a time that is not one is left
  // out, and the page to read is given by the sequence to go back from.
  // Tried with no filter, every filter, blanks, a broken time and a page
  // after the first. Risk: a search that silently drops a filter, or one
  // that narrows to an empty actor and finds nothing.
  it("puts the filled filters in the address", () => {
    expect(auditQuery(noFilter, null)).toBe("/api/audit");

    const from = new Date("2026-10-01T08:30").toISOString();
    const to = new Date("2026-10-29T17:00:05").toISOString();
    const query = new URL(
      auditQuery({ from: "2026-10-01T08:30", to: "2026-10-29T17:00:05", actor: " Founder ", action: "SignedIn", target: "line1" }, "audit-2026-10.sealed:4096"),
      "http://studio",
    ).searchParams;
    expect(Object.fromEntries(query)).toEqual({ from, to, actor: "Founder", action: "SignedIn", target: "line1", before: "audit-2026-10.sealed:4096" });

    expect(auditQuery({ ...noFilter, from: "not a time", actor: "   " }, null)).toBe("/api/audit");
  });
});

describe("viaText", () => {
  // Rule: how somebody proved who they were is read from the log's word for
  // it - session, password, first start, the code to start over, a command
  // at a terminal, one of a
  // service's keys with its id after "key:", the same key used through the
  // MCP server with its id after "mcp:" - and anything else counts as not
  // proven. Tried with each word, DataRelay itself noting something
  // ("dataRelay"), a key, a key through MCP and an unknown word. Risk: an
  // unknown way shown as a session, which would claim a proof the log does
  // not hold, or a change an AI asked for shown as the key's own.
  it("tells how whoever acted proved it", () => {
    expect(viaText(inEnglish, "session")).toBe("signed in");
    expect(viaText(inEnglish, "password")).toBe("with password");
    expect(viaText(inEnglish, "setup")).toBe("first start");
    expect(viaText(inEnglish, "key:a1b2")).toBe("API key a1b2");
    expect(viaText(inEnglish, "mcp:a1b2")).toBe("API key a1b2 via MCP");
    expect(viaText(inEnglish, "dataRelay")).toBe("DataRelay itself");
    expect(viaText(inEnglish, "startOverCode")).toBe("with the start-over code");
    expect(viaText(inEnglish, "terminal")).toBe("from a terminal");
    expect(viaText(inEnglish, "none")).toBe("not signed in");
    expect(viaText(inEnglish, "something new")).toBe("not signed in");
  });
});

describe("fileName", () => {
  // Rule: a problem's file is named without the server's folder, whichever
  // separator the server's system writes. Tried with a Windows and a Linux
  // path and a bare name. Risk: a server's folder layout shown to the browser.
  it("keeps only the file's name", () => {
    expect(fileName("C:\\ProgramData\\DataRelay\\audit\\audit-2026-10.sealed")).toBe("audit-2026-10.sealed");
    expect(fileName("/var/lib/datarelay/audit/audit-2026-10.sealed")).toBe("audit-2026-10.sealed");
    expect(fileName("audit-2026-10.sealed")).toBe("audit-2026-10.sealed");
  });
});

describe("changeField", () => {
  // Rule: a change to a station names its field as the station's forms do,
  // an account's role, grants and keys are named in words, and a field the
  // page does not know is shown as the log writes it. Tried with a station
  // path, Role, Grants, a key and an unknown field. Risk: an auditor who cannot tell
  // which setting a change was about.
  it("names the field a change is about", () => {
    expect(changeField(inEnglish, "StationApplied", 'Transactions["Load"].Steps[0].Execute.ProcedureName', noFieldPieces)).toBe(
      "Transaction Load › Step 1 · EXECUTE › Stored procedure",
    );
    expect(changeField(inEnglish, "RolesChanged", "Role", noFieldPieces)).toBe("Role");
    expect(changeField(inEnglish, "RolesChanged", "Grants", noFieldPieces)).toBe("Permissions");
    expect(changeField(inEnglish, "KeyCreated", "Keys[a1b2]", noFieldPieces)).toBe("API key a1b2");
    expect(changeField(inEnglish, "AccountCreated", "Something", noFieldPieces)).toBe("Something");
  });

  // Rule: a change of the audit copy names its two fields, destination and
  // trustedCertificates, in words, and only for that action; the same name
  // under another action is shown as the log writes it. Tried with both
  // fields and with "destination" under AccountCreated. Risk: an auditor
  // reading raw field names, or the page claiming a meaning for a field of
  // another action.
  it("names the fields of a change of the audit copy", () => {
    expect(changeField(inEnglish, "AuditCopyChanged", "destination", noFieldPieces)).toBe("Destination");
    expect(changeField(inEnglish, "AuditCopyChanged", "trustedCertificates", noFieldPieces)).toBe("Trusted certificates");
    expect(changeField(inEnglish, "AccountCreated", "destination", noFieldPieces)).toBe("destination");
  });

  // Rule: a credential set or removed names what it connects to in the words
  // of the form that sets it, and only under those two actions. Tried with
  // the server, what the form does not show, and "server" under another
  // action. Risk: an auditor who cannot tell that a line now writes to
  // another server.
  it("names the fields of a change of a credential", () => {
    expect(changeField(inEnglish, "CredentialSet", "server", noFieldPieces)).toBe("Server");
    expect(changeField(inEnglish, "CredentialRemoved", "otherSettings", noFieldPieces)).toBe("Other options of the connection");
    expect(changeField(inEnglish, "AccountCreated", "server", noFieldPieces)).toBe("server");
  });
});

describe("changeValue", () => {
  // Rule: a role and grants read as their names in the reader's language, a
  // key's label without its JSON quotes, no grant and nothing as no value, and
  // every other value exactly as the log holds it, JSON or not.
  // Tried with a role, a list of grants, an empty one, a label, null, a
  // station's JSON value and plain text. Risk: evidence rewritten on its way
  // to the auditor, or roles shown as raw JSON.
  it("shows a value before or after a change", () => {
    expect(changeValue(inEnglish, "Role", '"Maintainer"', join)).toBe("Maintenance technician");
    expect(changeValue(inEnglish, "Grants", '["TakeSnapshots","TranslateLogs"]', join)).toBe("Take snapshots + Translate logs");
    expect(changeValue(inEnglish, "Grants", "[]", join)).toBeNull();
    expect(changeValue(inEnglish, "Keys[a1b2]", '"Line 1 MES"', join)).toBe("Line 1 MES");
    expect(changeValue(inEnglish, "Role", null, join)).toBeNull();
    expect(changeValue(inEnglish, "Name", '"Press 4"', join)).toBe('"Press 4"');
    expect(changeValue(inEnglish, "Name", "plain text", join)).toBe("plain text");
  });
});

describe("wayInText", () => {
  // Rule: an entry's row says nothing beside the name of a person signed in,
  // and beside any other the way in: a service's key, the same key through MCP,
  // no proof at all; with nobody named it says the way in too. Risk: an AI's
  // change, or a name typed at the sign-in and never proved, read as that
  // person's own act by whoever does not open the entry.
  it("says how whoever acted got in, unless they signed in", () => {
    const by = (name: string | null, via: string) => wayInText(inEnglish, { name, via, address: null });
    expect(by("Mario", "session")).toBeNull();
    expect(by("Mario", "password")).toBeNull();
    expect(by("Mario", "none")).toBe(inEnglish("audit.via.none"));
    expect(by("line-mes", "key:a1b2")).toBe(inEnglish("audit.via.key", { id: "a1b2" }));
    expect(by("assistant", "mcp:a1b2")).toBe(inEnglish("audit.via.mcp", { id: "a1b2" }));
    expect(by(null, "dataRelay")).toBe(inEnglish("audit.via.dataRelay"));
  });
});
