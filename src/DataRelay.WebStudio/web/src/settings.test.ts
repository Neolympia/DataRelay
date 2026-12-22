import { describe, expect, it } from "vitest";
import type { ProtocolInfo } from "./catalog";
import { problemsByField, sameSettings, settingsForm, withSettings, type SettingsForm } from "./settings";
import type { StationFile } from "./transactions";

// A protocol as the catalog gives it, with an address and one field of
// choices, unlike any the server has.
const link: ProtocolInfo = {
  name: "link",
  label: "Link",
  path: "Plc.Link",
  controllers: ["Plc"],
  mostArrayElements: 10,
  overclockIntervals: [],
  findsLength: false,
  keepsCertificates: false,
  address: { key: "host", path: "Plc.Link.Host", label: "Host", hint: null, choices: [], unset: "", protection: null },
  fields: [{ key: "mode", path: "Plc.Link.Mode", label: "Mode", hint: null, choices: ["Fast", "Safe"], unset: "Open", protection: null }],
  advised: {},
};

const complete: StationFile = {
  name: "Line 1",
  controller: "Plc",
  plc: { link: { host: "link://10.0.5.12", mode: "Safe" } },
  database: { credential: "PlantDb", store: {} },
  timeouts: { readMs: 500, executeMs: 4000, writeMs: 700 },
  maxConcurrentExecutions: 8,
  transactions: [{ name: "Load" }],
};

const typed = (file: StationFile, change: Partial<SettingsForm>) => withSettings(file, { ...settingsForm(file, link), ...change }, link);

describe("station settings", () => {
  // A station whose file has no timeouts is offered 2000 ms to read, 10000
  // to run a procedure and 2000 to write; one that has them shows its own;
  // the protocol's fields are those of its section, found whatever the case
  // of its key, and a field the file leaves out shows what the server reads
  // for it. Risk: a form that hides what the file holds, or offers nothing
  // to start from.
  it("shows the file's settings, proposing timeouts where it has none", () => {
    expect(settingsForm(complete, link)).toEqual({
      name: "Line 1",
      controller: "Plc",
      plc: { host: "link://10.0.5.12", mode: "Safe" },
      credential: "PlantDb",
      readMs: "500",
      executeMs: "4000",
      writeMs: "700",
      maxConcurrentExecutions: "8",
    });
    expect(settingsForm({ name: "Draft", plc: { LINK: { host: "h" } } }, link)).toMatchObject({
      plc: { host: "h", mode: "Open" },
      readMs: "2000",
      executeMs: "10000",
      writeMs: "2000",
      maxConcurrentExecutions: "",
    });
  });

  // Saving the settings changes only them: the transactions and anything
  // else in the file go back as they were. Risk: editing the settings
  // losing a station's transactions.
  it("leaves the rest of the file as it was", () => {
    const { file } = typed({ ...complete, extra: 1 } as StationFile, { name: "Line 2" });

    expect(file).toMatchObject({ name: "Line 2", transactions: [{ name: "Load" }], extra: 1 });
  });

  // A field left empty, or holding only blanks, is left out of the file
  // rather than written empty, and a timeouts group emptied whole goes with
  // it; an address goes as typed, for the server to complete, under the
  // section's key as the file writes it. Risk: an empty value the server
  // reads as given, a page completing addresses its own way, or a second
  // section written beside the first.
  it("leaves empty fields out and sends the address as typed", () => {
    const { file } = typed(complete, {
      name: " ",
      credential: "",
      readMs: "",
      executeMs: "",
      writeMs: "",
      maxConcurrentExecutions: "",
      plc: { host: " 10.0.5.13 ", mode: "Fast" },
    });

    expect(file.name).toBeUndefined();
    expect(file.database?.credential).toBeUndefined();
    expect(file.timeouts).toBeUndefined();
    expect(file.maxConcurrentExecutions).toBeUndefined();
    expect(file.plc).toEqual({ link: { host: "10.0.5.13", mode: "Fast" } });
    expect(typed({ ...complete, plc: { Link: { host: "h" } } }, { plc: { host: "g", mode: "Open" } }).file.plc).toEqual({ Link: { host: "g" } });
  });

  // Writing the credential keeps the database section the file holds as
  // written; the protocol's section keeps whatever else it holds, and every
  // field of it the form did not change, a value of another kind written by
  // hand included; all for the server to judge. Risk: a field written by
  // hand in a section dropped or retyped without a word, so the station
  // changes behind the person's back.
  it("keeps the file's sections as written", () => {
    const sections: StationFile = { ...complete, plc: { link: { host: 7, kept: 2 } }, database: { credential: "Old", store: { kept: 1 } } };
    const { file } = typed(sections, { credential: "New" });
    expect(file.database).toEqual({ credential: "New", store: { kept: 1 } });
    expect(file.plc).toEqual({ link: { host: 7, kept: 2 } });
    expect(typed(sections, { plc: { host: "7", mode: "Safe" } }).file.plc).toEqual({ link: { host: 7, kept: 2, mode: "Safe" } });
  });

  // A field of the protocol's section is found whatever the case of its key,
  // as the server reads it, and a change to it is written under the key the
  // file holds. Risk: a field written by hand shown empty, and a change to
  // it written as a second key beside the first.
  it("finds the section's fields whatever their case", () => {
    const written: StationFile = { ...complete, plc: { link: { HOST: "h", Mode: "Fast" } } };

    expect(settingsForm(written, link).plc).toEqual({ host: "h", mode: "Fast" });
    expect(typed(written, { plc: { host: "g", mode: "Fast" } }).file.plc).toEqual({ link: { HOST: "g", Mode: "Fast" } });
  });

  // A number is written only when it reads as a whole number a 32-bit
  // integer holds, signs and blanks around it allowed; anything else is
  // named and left out, while the range is the server's to judge. Risk: a
  // value the server cannot read making it refuse the whole station.
  it("writes whole numbers only", () => {
    for (const value of ["1.5", "abc", "1e3", "2147483648"]) {
      const { file, invalid } = typed(complete, { readMs: value });
      expect(invalid).toEqual(["readMs"]);
      expect(file.timeouts?.readMs).toBeUndefined();
    }
    expect(typed(complete, { readMs: "12", executeMs: " +7 ", writeMs: "-5" })).toMatchObject({
      file: { timeouts: { readMs: 12, executeMs: 7, writeMs: -5 } },
      invalid: [],
    });
  });

  // Two stations hold the same settings whatever order their keys were
  // written in, and differ as soon as any one setting does. Risk: a form
  // that asks before leaving with nothing changed, or lets a change go
  // unasked.
  it("compares settings, not the file's layout", () => {
    const reordered = Object.fromEntries(Object.entries(complete).reverse()) as StationFile;
    const changes: Partial<SettingsForm>[] = [
      { name: "x" },
      { controller: "Other" },
      { plc: { host: "other", mode: "Safe" } },
      { plc: { host: "link://10.0.5.12", mode: "Fast" } },
      { credential: "Other" },
      { readMs: "1" },
      { executeMs: "1" },
      { writeMs: "1" },
      { maxConcurrentExecutions: "1" },
    ];

    expect(
      sameSettings(
        complete,
        {
          ...reordered,
          plc: { link: { mode: "Safe", host: "link://10.0.5.12" } },
          timeouts: { writeMs: 700, executeMs: 4000, readMs: 500 },
        },
        link,
      ),
    ).toBe(true);
    for (const change of changes) {
      expect(sameSettings(complete, typed(complete, change).file, link)).toBe(false);
    }
  });

  // Each of the server's problems goes beside the field it names, a field of
  // the protocol's section by the path the catalog gives; one about the
  // timeouts as a whole goes with the first of them, any other about how
  // the PLC is reached (the part, its section, a protocol that does not
  // speak to the controller) with the PLC's address, or with the controller
  // when no protocol is known, any other about the database (the part or
  // its section) with its credential, and one about the transactions is not
  // a setting's. Risk: a problem shown beside the wrong field, or not at
  // all.
  it("places the server's problems by field", () => {
    const problems = [
      { path: "Timeouts", code: "", message: "missing" },
      { path: "Timeouts.WriteMs", code: "", message: "positive" },
      { path: "MaxConcurrentExecutions", code: "", message: "range" },
      { path: "Plc", code: "", message: "missing" },
      { path: "Plc.Link", code: "", message: "unsupported" },
      { path: "Plc.Link.Mode", code: "", message: "open" },
      { path: "Database", code: "", message: "no database" },
      { path: "Database.Store", code: "", message: "unreadable" },
      { path: "Database.Credential", code: "", message: "invalid name" },
      { path: "Transactions[0].Name", code: "", message: "required" },
    ];
    const placed = problemsByField(problems, link);

    expect([...placed.keys()]).toEqual(["readMs", "writeMs", "maxConcurrentExecutions", "plc:host", "plc:mode", "credential"]);
    expect(placed.get("plc:host")?.map((problem) => problem.message)).toEqual(["missing", "unsupported"]);
    expect(placed.get("credential")?.map((problem) => problem.message)).toEqual(["no database", "unreadable", "invalid name"]);
    expect(
      problemsByField(problems, null)
        .get("controller")
        ?.map((problem) => problem.message),
    ).toEqual(["missing", "unsupported", "open"]);
  });
});
