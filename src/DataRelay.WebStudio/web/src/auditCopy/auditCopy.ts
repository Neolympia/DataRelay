import type { ComponentProps } from "react";
import { read, send, type Outcome } from "../access";
import type { Key } from "../i18n/en";
import type { StatusMark } from "../StatusMark";

type AuditCopyState = "Off" | "Connecting" | "Copying" | "Lost";
type AuditCopyProblem = "Unreachable" | "Certificate" | "Settings" | "Local";

const problemTexts: Record<AuditCopyProblem, Key> = {
  Unreachable: "auditCopy.problem.Unreachable",
  Certificate: "auditCopy.problem.Certificate",
  Settings: "auditCopy.problem.Settings",
  Local: "auditCopy.problem.Local",
};

// AuditCopyStatus on the server: problem and since are set only while the
// server cannot be reached.
export type AuditCopyStatus = { state: AuditCopyState; problem: AuditCopyProblem | null; since: string | null; copiedThrough: number };

// What AuditCopyView answers: the destination (none when the copy
// is off), the fingerprints of the certificates trusted for it, and how the
// copy goes.
export type AuditCopyView = {
  host: string | null;
  port: number | null;
  trustedCertificates: string | null;
  fingerprints: string[];
  status: AuditCopyStatus;
};

export type AuditCopyTarget = { host: string; port: number; trustedCertificates: string };

// The port syslog over TLS is assigned (RFC 5425).
export const usualPort = 6514;

export function readAuditCopy(): Promise<AuditCopyView | null> {
  return read<AuditCopyView>("/api/audit-copy");
}

export function saveAuditCopy(target: AuditCopyTarget): Promise<Outcome<AuditCopyView>> {
  return send<AuditCopyView>("/api/audit-copy", target, "PUT");
}

export function stopAuditCopy(): Promise<Outcome> {
  return send("/api/audit-copy", undefined, "DELETE");
}

// The sentence that says how the copy goes, apart from the entry number and
// the time, which the caller adds. A lost copy says why when it knows.
export function statusKey(status: AuditCopyStatus): Key {
  switch (status.state) {
    case "Off":
      return "auditCopy.state.Off";
    case "Connecting":
      return "auditCopy.state.Connecting";
    case "Copying":
      return "auditCopy.state.Copying";
    case "Lost":
      return status.problem === null ? "auditCopy.state.Lost" : problemTexts[status.problem];
  }
}

// Each state of the copy in a shape, a colour and a word. A copy that is off or lost
// weakens the proof but does not say the log is false, so it is amber, never the
// pink of a broken chain.
export const copyLooks: Record<AuditCopyState, { shape: ComponentProps<typeof StatusMark>["shape"]; colour: string; word: Key }> = {
  Off: { shape: "warn", colour: "text-warn", word: "auditCopy.short.Off" },
  Connecting: { shape: "half", colour: "text-cyan", word: "auditCopy.short.Connecting" },
  Copying: { shape: "filled", colour: "text-acid", word: "auditCopy.short.Copying" },
  Lost: { shape: "warn", colour: "text-warn", word: "auditCopy.short.Lost" },
};

// The moment the copy was lost, in the reader's language and time zone, or a
// dash when the server gave none.
export function sinceText(status: AuditCopyStatus, language: string): string {
  return status.since === null ? "—" : new Intl.DateTimeFormat(language, { dateStyle: "medium", timeStyle: "medium" }).format(new Date(status.since));
}
