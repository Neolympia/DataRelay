import { send, type Outcome } from "../access";
import type { SnapshotSummary } from "../snapshot/snapshot";

export type Restored = { setAsideIn: string | null; snapshot: SnapshotSummary };

// FirstStartEndpoints.RestoreRequest on the server: both files in base64.
export type RestoreRequest = {
  code?: string;
  keyCopy: string;
  keyCopyPassword: string;
  snapshot: string;
  snapshotPassword: string;
};

export function restoreInstallation(request: RestoreRequest): Promise<Outcome<Restored>> {
  return send<Restored>("/api/first-start/restore", request);
}
