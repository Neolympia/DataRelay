import { describe, expect, it } from "vitest";
import type { EngineSnapshot, RunOutcome, StationStatus } from "./engine";
import { newsOf, nothingKnown } from "./news";

function plant(stations: { name: string; status: StationStatus; outcomes?: Record<string, RunOutcome> }[]): EngineSnapshot {
  return {
    version: 1,
    stations: stations.map(({ name, status, outcomes = {} }) => ({
      name,
      address: "",
      status,
      since: "2026-01-01T00:00:00Z",
      lastConnectionError: null,
      warnings: [],
      transactions: Object.entries(outcomes).map(([transaction, lastOutcome]) => ({
        name: transaction,
        procedureName: "",
        runs: 1,
        failures: 0,
        lastOutcome,
        lastRunAt: null,
        lastDurationMs: null,
        lastErrorMessage: null,
        overclockMs: null,
      })),
    })),
  };
}

describe("newsOf", () => {
  // What the page holds when it opens is nobody's news: a station or a
  // transaction is news only once it changes. Risk: a screen reader reading
  // out the whole plant each time the page opens or a station is added.
  it("says nothing of what it sees for the first time", () => {
    const known = nothingKnown();
    expect(newsOf(known, plant([{ name: "Line1", status: "Waiting", outcomes: { Load: "Failed" } }]))).toEqual([]);
  });

  // A station is news when its link to the PLC is made or lost, and not when
  // it only goes from waiting to trying again. Risk: a station that cannot
  // reach its PLC said aloud at every attempt, or one that lost it said
  // nothing about.
  it("tells a link made or lost, not the attempts between", () => {
    const known = nothingKnown();
    newsOf(known, plant([{ name: "Line1", status: "Connected" }]));
    expect(newsOf(known, plant([{ name: "Line1", status: "Waiting" }]))).toEqual([{ kind: "disconnected", station: "Line1" }]);
    expect(newsOf(known, plant([{ name: "Line1", status: "Connecting" }]))).toEqual([]);
    expect(newsOf(known, plant([{ name: "Line1", status: "Waiting" }]))).toEqual([]);
    expect(newsOf(known, plant([{ name: "Line1", status: "Connected" }]))).toEqual([{ kind: "connected", station: "Line1" }]);
  });

  // A transaction is news when its runs start failing or succeed again,
  // compared across the run in progress; a failure after a failure is not.
  // Risk: a PLC that asks every second, all failing, drowning everything else
  // a screen reader has to say, or a run going on hiding that it failed again.
  it("tells runs that start failing or succeed again, once", () => {
    const known = nothingKnown();
    const runs = (outcome: RunOutcome) => newsOf(known, plant([{ name: "Line1", status: "Connected", outcomes: { Load: outcome } }]));
    runs("Succeeded");
    expect(runs("Running")).toEqual([]);
    expect(runs("Failed")).toEqual([{ kind: "failing", station: "Line1", transaction: "Load" }]);
    expect(runs("Running")).toEqual([]);
    expect(runs("Failed")).toEqual([]);
    expect(runs("Succeeded")).toEqual([{ kind: "recovered", station: "Line1", transaction: "Load" }]);
  });
});
