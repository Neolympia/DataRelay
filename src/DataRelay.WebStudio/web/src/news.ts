import type { EngineSnapshot, RunOutcome } from "./engine";

// A change worth saying aloud while the page is open: a station's link to its
// PLC made or lost, a transaction's runs starting to fail or succeeding
// again, DataRelay itself going away or coming back. A run is not news on its
// own: a PLC asking every second would drown everything else a screen reader
// has to say.
export type News =
  | { kind: "connected" | "disconnected"; station: string }
  | { kind: "failing" | "recovered"; station: string; transaction: string }
  | { kind: "offline" | "online" };

type Settled = Extract<RunOutcome, "Succeeded" | "Failed">;

// What was last seen of each station and of each transaction's last finished
// run, so that only a change is news.
export type Known = { connected: Map<string, boolean>; settled: Map<string, Settled> };

export const nothingKnown = (): Known => ({ connected: new Map(), settled: new Map() });

// Records the snapshot in known and returns what changed since the last one.
// A station or a transaction seen for the first time is nobody's news: the
// page already shows it as it is. A run still going says nothing of how the
// runs go, so only finished ones are compared.
export function newsOf(known: Known, snapshot: EngineSnapshot): News[] {
  const news: News[] = [];
  for (const station of snapshot.stations) {
    const connected = station.status === "Connected";
    const was = known.connected.get(station.name);
    if (was !== undefined && was !== connected) {
      news.push({ kind: connected ? "connected" : "disconnected", station: station.name });
    }
    known.connected.set(station.name, connected);

    for (const transaction of station.transactions) {
      const outcome = transaction.lastOutcome;
      if (outcome !== "Succeeded" && outcome !== "Failed") {
        continue;
      }
      const key = `${station.name}\n${transaction.name}`;
      const before = known.settled.get(key);
      if (before !== undefined && before !== outcome) {
        news.push({ kind: outcome === "Failed" ? "failing" : "recovered", station: station.name, transaction: transaction.name });
      }
      known.settled.set(key, outcome);
    }
  }
  return news;
}
