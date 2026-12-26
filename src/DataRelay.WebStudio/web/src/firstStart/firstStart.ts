import { send, type Outcome } from "../access";
import type { SnapshotSummary } from "../snapshot/snapshot";

export type Restored = { setAsideIn: string | null; snapshot: SnapshotSummary };

// FirstStartEndpoints.RestoreRequest on the server: both files in base64.
export type RestoreRequest = {
  keyCopy: string;
  keyCopyPassword: string;
  snapshot: string;
  snapshotPassword: string;
};

// The one-time code goes in a header (FirstStartEndpoints.CodeHeader): the
// server asks for it before it reads the files. A header takes no other
// characters than these, and the code has no other.
export function restoreInstallation(request: RestoreRequest, code: string): Promise<Outcome<Restored>> {
  return send<Restored>("/api/first-start/restore", request, "POST", { "X-DataRelay-Setup-Code": code.replace(/[^\x20-\x7e]/g, "") });
}
