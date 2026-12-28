import { read } from "./access";
import { describeField, type FieldPieces } from "./fieldPath";
import type { Translate } from "./i18n";
import type { Key } from "./i18n/en";
import { grantTexts, isGrant, isRole, roleTexts } from "./roles";

// What the audit log records, in the server's order (AuditAction). The names
// are written to the log for good, so they never change.
export const auditActions = [
  "StationSaved",
  "StationDeleted",
  "StationApplied",
  "StationTakenOffline",
  "StationVersionApplied",
  "StationApproved",
  "FourEyesOn",
  "FourEyesOff",
  "AccountCreated",
  "AccountRemoved",
  "RolesChanged",
  "PasswordChanged",
  "OwnerRecovered",
  "KeyCreated",
  "KeyRevoked",
  "SignedIn",
  "SignedOut",
  "WrongPassword",
  "LockedOut",
  "CertificateTrusted",
  "CertificateDistrusted",
  "CertificateDiscarded",
  "StringLengthAsked",
  "StringLengthAnswered",
  "KeyCopyExported",
  "SnapshotExported",
  "SnapshotImported",
  "SnapshotRestoreCancelled",
  "SnapshotRestored",
  "CredentialSet",
  "CredentialRemoved",
  "StartedOver",
  "DataKeyRestored",
  "DataKeyUnlocked",
  "KeyPasswordsOn",
  "KeyPasswordsOff",
  "KeySlotGiven",
  "KeySlotTakenAway",
  "InstallationRestored",
  "ChangeFailed",
  "AuditCopyChanged",
  "AuditCopyInterrupted",
  "AuditCopyResumed",
  "AuditCopyLogShorter",
  "AuditEndUnknown",
  "AuditEndMissing",
  "LogsTranslated",
  "DeviceSearchStarted",
] as const;

export type AuditAction = (typeof auditActions)[number];

// The words each action is shown with.
export const auditActionTexts: Record<AuditAction, Key> = {
  StationSaved: "audit.action.StationSaved",
  StationDeleted: "audit.action.StationDeleted",
  StationApplied: "audit.action.StationApplied",
  StationTakenOffline: "audit.action.StationTakenOffline",
  StationVersionApplied: "audit.action.StationVersionApplied",
  StationApproved: "audit.action.StationApproved",
  FourEyesOn: "audit.action.FourEyesOn",
  FourEyesOff: "audit.action.FourEyesOff",
  AccountCreated: "audit.action.AccountCreated",
  AccountRemoved: "audit.action.AccountRemoved",
  RolesChanged: "audit.action.RolesChanged",
  PasswordChanged: "audit.action.PasswordChanged",
  OwnerRecovered: "audit.action.OwnerRecovered",
  KeyCreated: "audit.action.KeyCreated",
  KeyRevoked: "audit.action.KeyRevoked",
  SignedIn: "audit.action.SignedIn",
  SignedOut: "audit.action.SignedOut",
  WrongPassword: "audit.action.WrongPassword",
  LockedOut: "audit.action.LockedOut",
  CertificateTrusted: "audit.action.CertificateTrusted",
  CertificateDistrusted: "audit.action.CertificateDistrusted",
  CertificateDiscarded: "audit.action.CertificateDiscarded",
  StringLengthAsked: "audit.action.StringLengthAsked",
  StringLengthAnswered: "audit.action.StringLengthAnswered",
  KeyCopyExported: "audit.action.KeyCopyExported",
  SnapshotExported: "audit.action.SnapshotExported",
  SnapshotImported: "audit.action.SnapshotImported",
  SnapshotRestoreCancelled: "audit.action.SnapshotRestoreCancelled",
  SnapshotRestored: "audit.action.SnapshotRestored",
  CredentialSet: "audit.action.CredentialSet",
  CredentialRemoved: "audit.action.CredentialRemoved",
  StartedOver: "audit.action.StartedOver",
  DataKeyRestored: "audit.action.DataKeyRestored",
  DataKeyUnlocked: "audit.action.DataKeyUnlocked",
  KeyPasswordsOn: "audit.action.KeyPasswordsOn",
  KeyPasswordsOff: "audit.action.KeyPasswordsOff",
  KeySlotGiven: "audit.action.KeySlotGiven",
  KeySlotTakenAway: "audit.action.KeySlotTakenAway",
  InstallationRestored: "audit.action.InstallationRestored",
  ChangeFailed: "audit.action.ChangeFailed",
  AuditCopyChanged: "audit.action.AuditCopyChanged",
  AuditCopyInterrupted: "audit.action.AuditCopyInterrupted",
  AuditCopyResumed: "audit.action.AuditCopyResumed",
  AuditCopyLogShorter: "audit.action.AuditCopyLogShorter",
  AuditEndUnknown: "audit.action.AuditEndUnknown",
  AuditEndMissing: "audit.action.AuditEndMissing",
  LogsTranslated: "audit.action.LogsTranslated",
  DeviceSearchStarted: "audit.action.DeviceSearchStarted",
};

// What fills the log without changing anything, so its rows are quieter than the others.
export const quietActions: ReadonlySet<AuditAction> = new Set(["SignedIn", "SignedOut"]);

// What the log records of something refused or gone wrong.
export const failureActions: ReadonlySet<AuditAction> = new Set([
  "WrongPassword",
  "LockedOut",
  "ChangeFailed",
  "AuditCopyInterrupted",
  "AuditCopyLogShorter",
  "AuditEndUnknown",
  "AuditEndMissing",
]);

// An entry as the server hands it to the auditor (AuditFound): intact is
// whether its text is still the one its hash was taken over.
type AuditEntry = {
  sequence: number;
  time: string;
  action: AuditAction;
  actor: AuditActor;
  target: string | null;
  reason: string | null;
  changes: AuditChange[] | null;
  detail: string | null;
  refers: number | null;
};

export type AuditActor = { name: string | null; via: string; address: string | null };

type AuditChange = { field: string; before: string | null; after: string | null };

export type AuditFound = { entry: AuditEntry; intact: boolean };

// Next is where this page stopped, handed back as it came for the page after
// it; null when nothing older matches.
export type AuditPage = { entries: AuditFound[]; next: string | null };

export type AuditProblemKind = "Unreadable" | "Altered" | "OutOfChain" | "EndMissing";

export const auditProblemTexts: Record<AuditProblemKind, Key> = {
  Unreadable: "audit.problem.Unreadable",
  Altered: "audit.problem.Altered",
  OutOfChain: "audit.problem.OutOfChain",
  EndMissing: "audit.problem.EndMissing",
};

// The walk over the whole chain (AuditVerification). FromOrigin is false
// when the oldest entry present is not the first ever written: the oldest
// months were archived.
export type AuditVerification = {
  entries: number;
  first: number | null;
  last: number | null;
  fromOrigin: boolean;
  intact: boolean;
  problems: { file: string; line: number; kind: AuditProblemKind }[];
};

// What the auditor narrows the log to; an empty field lets everything
// through. From and To are the browser's local date and time, as a
// datetime-local field gives them; the server leaves out To itself, so the
// page calls it "Before".
export type AuditFilter = { from: string; to: string; actor: string; action: AuditAction | ""; target: string };

export const noFilter: AuditFilter = { from: "", to: "", actor: "", action: "", target: "" };

// The page of entries older than Before (none: the newest), as many as the
// server gives by default, with the filter
// in the address as the server reads it. Times travel as instants, so the
// server and the browser agree on them whatever their time zones.
export function auditQuery(filter: AuditFilter, before: string | null): string {
  const query = new URLSearchParams();
  const instant = (local: string) => (local === "" || Number.isNaN(Date.parse(local)) ? null : new Date(local).toISOString());
  const add = (name: string, value: string | null) => {
    if (value !== null && value.trim() !== "") {
      query.set(name, value.trim());
    }
  };
  add("from", instant(filter.from));
  add("to", instant(filter.to));
  add("actor", filter.actor);
  add("action", filter.action);
  add("target", filter.target);
  add("before", before);
  const text = query.toString();
  return text === "" ? "/api/audit" : `/api/audit?${text}`;
}

// The most problems the server lists (AuditVerifier.MaxProblems): a list
// that long may have stopped short of the rest.
export const listedProblems = 100;

export function readAudit(filter: AuditFilter, before: string | null): Promise<AuditPage | null> {
  return read<AuditPage>(auditQuery(filter, before));
}

export function verifyAudit(): Promise<AuditVerification | null> {
  return read<AuditVerification>("/api/audit/verify");
}

// How whoever acted proved it (AuditActor.Via), as the reader is told: a
// session, a password typed with this very request, the first start, one of
// a service's keys by its id, the same key used through the MCP server,
// DataRelay itself noting something, the code to start over, a command
// typed at a terminal, or nothing at all.
const plainVias = ["session", "password", "setup", "dataRelay", "startOverCode", "terminal"] as const;

const plainViaTexts: Record<(typeof plainVias)[number] | "none", Key> = {
  session: "audit.via.session",
  password: "audit.via.password",
  setup: "audit.via.setup",
  dataRelay: "audit.via.dataRelay",
  startOverCode: "audit.via.startOverCode",
  terminal: "audit.via.terminal",
  none: "audit.via.none",
};

export function viaText(t: Translate, via: string): string {
  if (via.startsWith("key:")) {
    return t("audit.via.key", { id: via.slice("key:".length) });
  }
  if (via.startsWith("mcp:")) {
    return t("audit.via.mcp", { id: via.slice("mcp:".length) });
  }
  return t(plainViaTexts[plainVias.find((each) => each === via) ?? "none"]);
}

// The way in an entry's row says beside whoever acted, null for a person signed
// in: a key, an AI through MCP or a name nobody proved is told apart without
// opening the entry.
export function wayInText(t: Translate, actor: AuditActor): string | null {
  return actor.name !== null && (actor.via === "session" || actor.via === "password") ? null : viaText(t, actor.via);
}

// The file a problem was found in, by its name: the folder is the server's,
// and means nothing in a browser.
export function fileName(path: string): string {
  return path.split(/[\\/]/).pop() ?? path;
}

// The fields the audit copy's change records (AuditCopyEndpoints), each as
// its text says it.
const auditCopyFields = ["destination", "trustedCertificates"] as const;

type AuditCopyField = (typeof auditCopyFields)[number];

const auditCopyFieldTexts: Record<AuditCopyField, Key> = {
  destination: "audit.field.destination",
  trustedCertificates: "audit.field.trustedCertificates",
};

function isAuditCopyField(field: string): field is AuditCopyField {
  return (auditCopyFields as readonly string[]).includes(field);
}

// The fields a credential's change records (CredentialChanges), in the words
// of the form that sets them.
const credentialFields = ["server", "standbyServer", "database", "login", "trustCertificate", "otherSettings"] as const;

type CredentialField = (typeof credentialFields)[number];

const credentialFieldTexts: Record<CredentialField, Key> = {
  server: "databases.server",
  standbyServer: "audit.field.standbyServer",
  database: "databases.database",
  login: "databases.login",
  trustCertificate: "databases.trust",
  otherSettings: "audit.field.otherSettings",
};

function isCredentialField(field: string): field is CredentialField {
  return (credentialFields as readonly string[]).includes(field);
}

const stationActions: ReadonlySet<AuditAction> = new Set(["StationSaved", "StationDeleted", "StationApplied"]);

// The field a change is about, in the reader's words: a station's fields as
// its forms name them, with the words of its pieces, an account's role and
// grants, one of its keys by id.
export function changeField(t: Translate, action: AuditAction, field: string, pieces: FieldPieces): string {
  if (stationActions.has(action)) {
    return describeField(t, field, { path: "", node: undefined }, "", pieces);
  }
  if (field === "Role") {
    return t("audit.field.role");
  }
  if (field === "Grants") {
    return t("audit.field.grants");
  }
  if (action === "AuditCopyChanged" && isAuditCopyField(field)) {
    return t(auditCopyFieldTexts[field]);
  }
  if ((action === "CredentialSet" || action === "CredentialRemoved") && isCredentialField(field)) {
    return t(credentialFieldTexts[field]);
  }
  const key = /^Keys\[(.*)\]$/.exec(field);
  return key === null ? field : t("audit.field.key", { id: key[1] });
}

// A value before or after a change in the reader's words. A role and a key's
// label are written as a JSON string, grants as a JSON list; anything else is shown
// as the log holds it, since the log is the evidence. Null is no value, or no grant.
export function changeValue(t: Translate, field: string, value: string | null, join: (items: string[]) => string): string | null {
  if (value === null) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(value);
    if (field === "Role" && isRole(parsed)) {
      return t(roleTexts[parsed].name);
    }
    if (field === "Grants" && Array.isArray(parsed)) {
      return parsed.length === 0 ? null : join(parsed.map((grant) => (isGrant(grant) ? t(grantTexts[grant].name) : String(grant))));
    }
    if (field.startsWith("Keys[") && typeof parsed === "string") {
      return parsed;
    }
  } catch {
    // Not JSON: shown as written.
  }
  return value;
}
