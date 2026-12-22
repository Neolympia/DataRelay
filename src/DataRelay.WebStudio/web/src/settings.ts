import type { ProtocolInfo, SectionFieldInfo } from "./catalog";
import type { Problem, SectionFile, StationFile, Timeouts } from "./transactions";
import { within } from "./transactions";
import { wholeNumber } from "./wholeNumber";

// What the form offers a station whose file has no timeouts yet, as a start
// for whoever commissions it: reads and writes on the PLC are short, a stored
// procedure gets more room. The file holds them only once saved.
const proposedTimeouts: Timeouts = { readMs: 2000, executeMs: 10000, writeMs: 2000 };

// The settings as typed, numbers included, so a half-typed one is kept as
// it is until it reads as a whole number. The fields of the station's
// protocol, its address among them, are by their key in its section.
export type SettingsForm = {
  name: string;
  controller: string;
  plc: Record<string, string>;
  credential: string;
  readMs: string;
  executeMs: string;
  writeMs: string;
  maxConcurrentExecutions: string;
};

type OwnField = Exclude<keyof SettingsForm, "plc">;

// A field of the form: one of its own, or one of the protocol's by its key.
export type SettingsField = OwnField | `plc:${string}`;

export const plcField = (field: SectionFieldInfo): SettingsField => `plc:${field.key}`;

const numbers = ["readMs", "executeMs", "writeMs", "maxConcurrentExecutions"] as const satisfies OwnField[];

// Where the server's problems about each of its own fields are found in the
// station; the protocol's fields carry their paths in the catalog.
const paths: Record<OwnField, string> = {
  name: "Name",
  controller: "Controller",
  credential: "Database.Credential",
  readMs: "Timeouts.ReadMs",
  executeMs: "Timeouts.ExecuteMs",
  writeMs: "Timeouts.WriteMs",
  maxConcurrentExecutions: "MaxConcurrentExecutions",
};

const fieldsOf = (protocol: ProtocolInfo | null): SectionFieldInfo[] => (protocol === null ? [] : [protocol.address, ...protocol.fields]);

// The key an object writes a name under, whatever its case, as the server
// reads it; the name itself when the object does not hold it.
function keyIn(holder: object, name: string): string {
  return Object.keys(holder).find((key) => key.toLowerCase() === name.toLowerCase()) ?? name;
}

function sectionKey(file: StationFile, protocol: ProtocolInfo): string {
  return keyIn(file.plc ?? {}, protocol.name);
}

function sectionOf(file: StationFile, protocol: ProtocolInfo): SectionFile {
  return file.plc?.[sectionKey(file, protocol)] ?? {};
}

// What a field of the section shows: as the file writes it, or what the
// server reads when the file leaves it out; a value of another kind,
// written by hand, as JSON, for the server's problem to explain.
function shownValue(section: SectionFile, field: SectionFieldInfo): string {
  const value = section[keyIn(section, field.key)];
  return value === undefined || value === null ? field.unset : typeof value === "string" ? value : JSON.stringify(value);
}

// The file's settings as the form shows them, the protocol's fields as its
// section holds them.
export function settingsForm(file: StationFile, protocol: ProtocolInfo | null): SettingsForm {
  const timeouts = file.timeouts ?? proposedTimeouts;
  const section = protocol === null ? {} : sectionOf(file, protocol);
  return {
    name: file.name ?? "",
    controller: file.controller ?? "",
    plc: Object.fromEntries(fieldsOf(protocol).map((field) => [field.key, shownValue(section, field)])),
    credential: file.database?.credential ?? "",
    readMs: text(timeouts.readMs),
    executeMs: text(timeouts.executeMs),
    writeMs: text(timeouts.writeMs),
    maxConcurrentExecutions: text(file.maxConcurrentExecutions),
  };
}

function text(value: number | undefined): string {
  return value === undefined ? "" : String(value);
}

// The station with the form's settings and the rest of the file untouched:
// the protocol's section keeps what the form does not show, and every field
// whose value was not changed, as written, under the key it is written with;
// the database part keeps its provider's section; all for the server to
// judge. A field left empty is left out of the file, where it shows as
// missing among the station's problems; a number that is not a whole one is
// not written at all, since the server would refuse the whole station, and
// is named instead. The address goes as typed: the server completes it as
// its protocol does.
export function withSettings(file: StationFile, form: SettingsForm, protocol: ProtocolInfo | null): { file: StationFile; invalid: SettingsField[] } {
  const invalid = numbers.filter((field) => wholeNumber(form[field]) === null);
  const [readMs, executeMs, writeMs, maxConcurrentExecutions] = numbers.map((field) => wholeNumber(form[field]) ?? undefined);
  const timed = readMs !== undefined || executeMs !== undefined || writeMs !== undefined;
  const section = protocol === null ? {} : sectionOf(file, protocol);
  const changed = fieldsOf(protocol).filter((field) => (form.plc[field.key] ?? "") !== shownValue(section, field));
  const plc =
    protocol === null || changed.length === 0
      ? file.plc
      : {
          ...file.plc,
          [sectionKey(file, protocol)]: {
            ...section,
            ...Object.fromEntries(changed.map((field) => [keyIn(section, field.key), filled(form.plc[field.key] ?? "")])),
          },
        };
  return {
    file: {
      ...file,
      name: filled(form.name),
      controller: filled(form.controller),
      plc,
      database: { ...file.database, credential: filled(form.credential) },
      timeouts: timed ? { readMs, executeMs, writeMs } : undefined,
      maxConcurrentExecutions,
    },
    invalid,
  };
}

function filled(value: string): string | undefined {
  const trimmed = value.trim();
  return trimmed === "" ? undefined : trimmed;
}

// Whether two stations hold the same settings, whatever order their keys
// were written in; the protocol's fields as the form shows them.
export function sameSettings(a: StationFile, b: StationFile, protocol: ProtocolInfo | null): boolean {
  const settings = (file: StationFile) => {
    const section = protocol === null ? {} : sectionOf(file, protocol);
    return JSON.stringify([
      file.name,
      file.controller,
      fieldsOf(protocol).map((field) => shownValue(section, field)),
      file.database?.credential,
      file.timeouts?.readMs,
      file.timeouts?.executeMs,
      file.timeouts?.writeMs,
      file.maxConcurrentExecutions,
    ]);
  };
  return settings(a) === settings(b);
}

// The server's problems by the field they are about; one about the station's
// timeouts as a whole goes with the first of them, any other about how the
// PLC is reached (the part, its section, a protocol that does not speak to
// the controller) with its address, or with the controller when no protocol
// is known, and any other about the database with its credential.
export function problemsByField(problems: Problem[], protocol: ProtocolInfo | null): Map<SettingsField, Problem[]> {
  const placed = new Map<SettingsField, Problem[]>();
  const sectionFields = fieldsOf(protocol);
  for (const found of problems) {
    const field: SettingsField | undefined =
      found.path === "Timeouts"
        ? "readMs"
        : ((Object.keys(paths) as OwnField[]).find((candidate) => within(found.path, paths[candidate])) ??
          sectionFields.map((each) => (within(found.path, each.path) ? plcField(each) : undefined)).find((each) => each !== undefined) ??
          (within(found.path, "Plc")
            ? protocol === null
              ? "controller"
              : plcField(protocol.address)
            : within(found.path, "Database")
              ? "credential"
              : undefined));
    if (field !== undefined) {
      placed.set(field, [...(placed.get(field) ?? []), found]);
    }
  }
  return placed;
}
