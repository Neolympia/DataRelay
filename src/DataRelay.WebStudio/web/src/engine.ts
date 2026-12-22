// The shapes the engine publishes, mirroring DataRelay.Engine.Observability.
// Enums travel as names, so a change on the server that renames one breaks
// the build here rather than silently painting the wrong colour.

export type StationStatus = "Waiting" | "Connecting" | "Connected" | "CredentialUnusable";

export type RunOutcome = "None" | "Running" | "Succeeded" | "Failed" | "Superseded";

export interface TransactionSnapshot {
  name: string;
  procedureName: string;
  runs: number;
  failures: number;
  lastOutcome: RunOutcome;
  lastRunAt: string | null;
  lastDurationMs: number | null;
  lastErrorMessage: string | null;
  // Null when the start condition is subscribed to.
  overclockMs: number | null;
}

// Code is the key of its text, which a piece of the server names; values
// fill it in.
export interface PlcWarning {
  code: string;
  values: Record<string, string | number>;
}

export interface StationSnapshot {
  name: string;
  address: string;
  status: StationStatus;
  since: string;
  lastConnectionError: string | null;
  // What the current session warns of, one per code: the station works,
  // less well than the PLC's own settings would let it.
  warnings: PlcWarning[];
  transactions: TransactionSnapshot[];
}

export interface EngineSnapshot {
  version: number;
  stations: StationSnapshot[];
}
