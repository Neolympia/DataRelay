import { read, send } from "./access";
import type { EngineSnapshot, StationSnapshot, StationStatus } from "./engine";
import type { PlcChildren, PlcEntry } from "./program/browse";
import type { Signature } from "./program/signature";
import type { Problem } from "./transactions";

// A saved file that needs a second person before it goes online, mirroring
// DraftApproval: who saved it since the station was last applied, null when
// that is not known, and who approved it, null while it waits for one.
export type DraftApproval = { savedBy: string[] | null; byKey: boolean; given: { by: string; at: string } | null };

// A station file as the editor lists it, mirroring StationSummary. Its
// approval is null when it can be applied without one.
export type StationSummary = {
  id: string;
  name: string | null;
  endpoint: string | null;
  transactions: number;
  overclocked: number;
  errors: Problem[];
  online: string | null;
  differs: boolean | null;
  onDisk: boolean;
  approval: DraftApproval | null;
};

export type StationList = { stations: StationSummary[] };

export const isUnreadable = (problem: { code: string }) => problem.code === "config.file.unreadable";

// A station not running at all is "NotApplied": its file exists, the engine
// has never been given it.
export type TileState = StationStatus | "NotApplied";

// One tile on the stations page: the file and what runs from it, seen as
// one thing. Key is how the page addresses the station - its file where it
// has one, its running name otherwise.
export type Tile = {
  key: string;
  name: string;
  named: boolean;
  endpoint: string | null;
  state: TileState;
  differs: boolean;
  fileGone: boolean;
  // A file the editor can apply: in a directory of station files, on disk.
  hasFile: boolean;
  // Its file will not open, so what it holds and any change to it are unknown.
  unreadable: boolean;
  problems: number;
  approval: DraftApproval | null;
  transactions: number;
  // Those whose start condition is read by Overclock: what runs where the
  // station runs, as the transactions are counted, the file otherwise.
  overclocked: number;
  failures: number;
  live: StationSnapshot | null;
};

// Whoever may not read the configuration gets only what runs; whoever may
// gets every file too, the ones never applied included.
export function tiles(snapshot: EngineSnapshot | null, list: StationList | null): Tile[] {
  const running = snapshot?.stations ?? [];
  const result: Tile[] = [];
  const shown = new Set<string>();

  for (const summary of list?.stations ?? []) {
    const live = running.find((station) => station.name === summary.online) ?? null;
    if (live !== null) {
      shown.add(live.name);
    }
    result.push({
      key: summary.id,
      name: summary.name ?? summary.id,
      named: summary.name !== null,
      endpoint: live?.address ?? summary.endpoint,
      state: live?.status ?? "NotApplied",
      differs: summary.differs === true,
      fileGone: !summary.onDisk,
      hasFile: summary.onDisk,
      unreadable: summary.errors.some(isUnreadable),
      problems: summary.errors.length,
      approval: summary.approval,
      transactions: live?.transactions.length ?? summary.transactions,
      overclocked: live === null ? summary.overclocked : overclockedOf(live),
      failures: failuresOf(live),
      live,
    });
  }

  for (const live of running.filter((station) => !shown.has(station.name))) {
    result.push({
      key: live.name,
      name: live.name,
      named: true,
      endpoint: live.address,
      state: live.status,
      differs: false,
      fileGone: false,
      hasFile: false,
      unreadable: false,
      problems: 0,
      approval: null,
      transactions: live.transactions.length,
      overclocked: overclockedOf(live),
      failures: failuresOf(live),
      live,
    });
  }

  // As people count: Linea2 before Linea10.
  return result.sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" }));
}

// A station needs somebody while it is not connected because of an error, or
// while the last run a transaction finished failed. Both rest on the error the
// engine keeps rather than on the state of the moment: an unreachable station
// alternates between waiting and connecting, a failing transaction passes through
// running at every retry, and a station just started waits with nothing wrong.
// Each of those read alone would blink or cry wolf. The cause is the engine's own
// message, the newest failure's when several failed.
export function attentionOf(tile: Tile): { cause: string | null } | null {
  const live = tile.live;
  if (live === null) {
    return null;
  }
  if (live.status !== "Connected" && live.lastConnectionError !== null) {
    return { cause: live.lastConnectionError };
  }
  const failed = live.transactions.filter((transaction) => transaction.lastErrorMessage !== null);
  if (failed.length === 0) {
    return null;
  }
  const newest = failed.reduce((latest, next) => ((next.lastRunAt ?? "") > (latest.lastRunAt ?? "") ? next : latest));
  return { cause: newest.lastErrorMessage };
}

// The stations that need somebody come first, so one never waits many screens
// down on a panel; each group keeps its order by name.
export function attentionFirst(all: Tile[]): Tile[] {
  return [...all.filter((tile) => attentionOf(tile) !== null), ...all.filter((tile) => attentionOf(tile) === null)];
}

// Whether a station's file can go online from its page: there is nothing to
// apply where the file is what already runs, and a file with known problems, or
// one a second person has yet to approve, would only be refused. Problems come
// first: mending one makes another text, to be approved again. Null where there
// is no file to apply.
export type ApplyState = "ready" | "problems" | "unapproved" | "applied";

export function applyState(tile: Tile): ApplyState | null {
  if (!tile.hasFile) {
    return null;
  }
  if (tile.problems > 0) {
    return "problems";
  }
  if (tile.state !== "NotApplied" && !tile.differs) {
    return "applied";
  }
  return tile.approval !== null && tile.approval.given === null ? "unapproved" : "ready";
}

function failuresOf(live: StationSnapshot | null): number {
  return live?.transactions.reduce((sum, transaction) => sum + transaction.failures, 0) ?? 0;
}

function overclockedOf(live: StationSnapshot): number {
  return live.transactions.filter((transaction) => transaction.overclockMs !== null).length;
}

// What people call a PLC by: its address and port, without the scheme and
// the path a protocol's address may carry.
export function hostOf(endpoint: string | null): string | null {
  if (endpoint === null || endpoint.trim() === "") {
    return null;
  }
  const match = /^[a-z.]+:\/\/([^/]+)/i.exec(endpoint.trim());
  return match ? match[1] : endpoint.trim();
}

export function listStations(): Promise<StationList | null> {
  return read<StationList>("/api/stations");
}

export type Created = { id: string; errors: Problem[] };

// Stamp is the one of the file as saved, for the next save to name.
export type Saved = { stamp: string; errors: Problem[] };

export const stations = {
  // The address goes as typed: the server completes it as the protocol does.
  // Fields are the protocol's choices, by their keys.
  create: (name: string, endpoint: string, controller: string, fields: Record<string, string>) =>
    send<Created>("/api/stations", { name, endpoint, controller, fields }),
  // Stamp is the one of the file the change was made from: the studio
  // refuses the save if the file has changed since.
  save: (id: string, station: object, stamp: string) => send<Saved>(`${stationPath(id)}?stamp=${encodeURIComponent(stamp)}`, station, "PUT"),
  // Read through send() rather than read(), so a refusal arrives with the
  // code that says why: no credential, no procedure, no database.
  signature: (id: string, procedure: string) => send<Signature>(`${stationPath(id)}/signature?procedure=${encodeURIComponent(procedure)}`, undefined, "GET"),
  // Only the file: what runs from it keeps running until taken offline.
  remove: (id: string, reason: string) => send<Changed>(`${stationPath(id)}/delete`, { reason }),
  // Here and in an approval, stamp is the one the comparison came with, so
  // what goes on is the file that was looked at and no other.
  apply: (id: string, stamp: string, reason: string) => send<Changed>(`${stationPath(id)}/apply`, { reason, stamp }),
  approve: (id: string, stamp: string) => send(`${stationPath(id)}/approve`, { stamp }),
  // By the name it runs under: what runs may have no file any more.
  takeOffline: (name: string, reason: string) => send<Changed>(`/api/online/${encodeURIComponent(name)}/take-offline`, { reason }),
  // Only when it tries changes, so no reason is asked.
  retry: (name: string) => send<Changed>(`/api/online/${encodeURIComponent(name)}/retry`),
};

// The PLCs of the saved stations, and a level of one's tree (its data
// blocks without a node). Read through send(), as the signature, so a
// refusal arrives with the code that says why.
export const plcs = {
  list: () => send<{ plcs: PlcEntry[] }>("/api/plcs", undefined, "GET"),
  children: (id: string, address: string | null) =>
    send<PlcChildren>(`/api/plcs/${encodeURIComponent(id)}/children${address === null ? "" : `?address=${encodeURIComponent(address)}`}`, undefined, "GET"),
  // A string's declared length, found by writes the PLC refuses.
  length: (id: string, address: string) => send<{ length: number; probes: number }>(`/api/plcs/${encodeURIComponent(id)}/length`, { address }),
};

// What a change to what runs answers when it is made: what did not stop it
// but should be looked at, such as procedures the database could not be asked
// about.
export type Changed = { warnings: Problem[] };

// What the page needs to show a station from the inside: its file, or what
// runs when the file is gone, with the file's problems and, when both sides
// exist, where they differ.
export type StationDetail = {
  id: string;
  offline: string | null;
  // The offline text's; null without one.
  stamp: string | null;
  errors: Problem[];
  warnings: Problem[];
  online: string | null;
};

// One field that differs between what runs and the file. Values are JSON as
// written; null is a side that lacks the field.
export type Difference = { path: string; online: string | null; offline: string | null };

// Stamp is the compared file's, null without one.
export type StationComparison = { differences: Difference[]; stamp: string | null };

export const stationPath = (id: string) => `/api/stations/${encodeURIComponent(id)}`;

export function readStation(id: string): Promise<StationDetail | null> {
  return read<StationDetail>(stationPath(id));
}

export function compareStation(id: string): Promise<StationComparison | null> {
  return read<StationComparison>(`${stationPath(id)}/compare`);
}
