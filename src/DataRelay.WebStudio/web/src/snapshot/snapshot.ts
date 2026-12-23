import { read, send, type Outcome } from "../access";
import { downloadUnderPassword, type Download } from "../keyCopy/keyCopy";

// SnapshotSummary on the server: names and counts, never a value.
export type SnapshotSummary = {
  madeAt: string;
  computer: string;
  stations: string[];
  credentials: string[];
  accounts: number;
  copiesAuditLog: boolean;
  fourEyes: boolean;
  httpsCertificate: boolean;
  protocolFiles: number;
};

// SnapshotStatus on the server.
export type SnapshotStatus = {
  lastSnapshot: string | null;
  snapshotDue: boolean;
  keyWorks: boolean;
  pending: SnapshotSummary | null;
  pendingUnreadable: boolean;
  keyCopyDue: boolean;
  computer: string;
};

// InstallationSnapshot.MaxFileBytes on the server: a larger file is no
// snapshot DataRelay wrote, and is refused here rather than sent.
export const maxFileBytes = 48 * 1024 * 1024;

export function readSnapshot(): Promise<SnapshotStatus | null> {
  return read<SnapshotStatus>("/api/snapshot");
}

// An empty password is none: the file is then sealed with the data key alone.
export function exportSnapshot(password: string): Promise<Outcome<Download>> {
  return downloadUnderPassword("/api/snapshot/export", password, "DataRelay.drsnapshot");
}

export function importSnapshot(file: string, password: string): Promise<Outcome<SnapshotSummary>> {
  return send("/api/snapshot/import", { file, password });
}

export function cancelRestore(): Promise<Outcome<unknown>> {
  return send("/api/snapshot/cancel");
}
