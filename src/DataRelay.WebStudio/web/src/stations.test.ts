import { describe, expect, it } from "vitest";
import type { EngineSnapshot, StationSnapshot } from "./engine";
import { applyState, attentionFirst, attentionOf, hostOf, tiles, type StationList, type StationSummary } from "./stations";

const live = (name: string, failures = 0): StationSnapshot => ({
  name,
  address: "opc.tcp://10.0.5.12:4840",
  status: "Connected",
  since: "2026-09-24T08:00:00Z",
  lastConnectionError: null,
  warnings: [],
  transactions: [
    {
      name: "Load",
      procedureName: "dbo.Load",
      runs: 3,
      failures,
      lastOutcome: "Succeeded",
      lastRunAt: null,
      lastDurationMs: null,
      lastErrorMessage: null,
      overclockMs: null,
    },
  ],
});

const file = (id: string, overrides: Partial<StationSummary> = {}): StationSummary => ({
  id,
  name: id,
  endpoint: "opc.tcp://10.0.9.1:4840",
  transactions: 2,
  overclocked: 0,
  errors: [],
  online: null,
  differs: null,
  onDisk: true,
  approval: null,
  ...overrides,
});

const snapshot = (...stations: StationSnapshot[]): EngineSnapshot => ({ version: 1, stations });
const list = (...stations: StationSummary[]): StationList => ({ stations });

// A station asks for somebody while it is not connected because of an error,
// waiting or retrying, or while the last run a transaction finished failed, a new
// run under way included, with the newest failure's message. A station just
// started, a connected station's old error, failures followed by a success, a
// station its session warns of something (it still works) and a
// station that does not run, ask for nobody. Risk: a tile that blinks at every
// retry, a whole plant lit red at every start, or an old cause shown when a newer
// one is the one to fix.
it("attentionOf asks for somebody only over what is wrong now", () => {
  const station = (overrides: Partial<StationSnapshot>) => tiles(snapshot({ ...live("Line"), ...overrides }), null)[0];
  const load = live("Line").transactions[0];

  expect(attentionOf(station({ status: "Waiting", lastConnectionError: "refused" }))).toEqual({ cause: "refused" });
  expect(attentionOf(station({ status: "Connecting", lastConnectionError: "refused" }))).toEqual({ cause: "refused" });
  expect(attentionOf(station({ status: "Waiting" }))).toBeNull();
  expect(attentionOf(station({ status: "Connecting" }))).toBeNull();
  expect(attentionOf(station({ lastConnectionError: "refused long ago" }))).toBeNull();
  expect(attentionOf(station({ transactions: [{ ...load, failures: 4 }] }))).toBeNull();
  expect(attentionOf(station({ warnings: [{ code: "warning.siemens.nodesByName", values: { count: 5000 } }] }))).toBeNull();
  expect(attentionOf(station({ transactions: [{ ...load, lastOutcome: "Running", lastErrorMessage: "timed out" }] }))).toEqual({ cause: "timed out" });
  expect(attentionOf(tiles(snapshot(), list(file("Never")))[0])).toBeNull();
  expect(
    attentionOf(
      station({
        transactions: [
          { ...load, lastOutcome: "Failed", lastRunAt: "2026-11-05T09:00:00Z", lastErrorMessage: "older" },
          { ...load, lastOutcome: "Failed", lastRunAt: "2026-11-05T10:00:00Z", lastErrorMessage: "newer" },
          { ...load, lastOutcome: "Failed", lastRunAt: "2026-11-05T08:00:00Z", lastErrorMessage: "oldest" },
        ],
      }),
    ),
  ).toEqual({ cause: "newer" });
});

// The tiles asking for somebody come before the others whatever their names,
// and each group keeps the order it was given. Risk: a failing station many
// screens down on a panel, or healthy tiles reshuffled by another's failure.
it("attentionFirst puts what is wrong now before the rest, in order", () => {
  const failing = (name: string): StationSnapshot => ({ ...live(name), status: "Waiting", lastConnectionError: "refused" });
  const names = (...stations: StationSnapshot[]) => attentionFirst(tiles(snapshot(...stations), null)).map((tile) => tile.name);

  expect(names(live("A"), failing("B"), live("C"), failing("D"))).toEqual(["B", "D", "A", "C"]);
  expect(names(live("A"), live("B"))).toEqual(["A", "B"]);
});

// A tile joins a station's file with what runs from it: the live state and
// counts from the engine, the problems and differences from the file. What
// runs is still shown to whoever may not read the files, and marked when its
// file was deleted, except in a single-file configuration. Risk: an operator
// who sees a station as fine while its file says otherwise, or who loses
// sight of a station that runs.
describe("tiles", () => {
  // A station file never applied appears as a tile in the state "not
  // applied", with the endpoint, transaction count and number of problems the
  // file itself gives. Risk: an operator taking a station that is not running
  // for one that is.
  it("shows a file never applied as not applied, with what the file says", () => {
    const [tile] = tiles(snapshot(), list(file("press3", { errors: [{ path: "Timeouts", code: "", message: "" }] })));

    expect(tile).toMatchObject({ key: "press3", state: "NotApplied", endpoint: "opc.tcp://10.0.9.1:4840", problems: 1, transactions: 2 });
  });

  // When a file has a running counterpart, its tile takes the live state,
  // endpoint and failure count from the engine, and whether it differs from
  // the file. Risk: a tile showing the file's idea of a station instead of
  // what really runs.
  it("joins a file with what runs from it, taking the live state and counts", () => {
    const [tile] = tiles(snapshot(live("Linea1", 2)), list(file("line1", { name: "Linea1", online: "Linea1", differs: true })));

    expect(tile).toMatchObject({ key: "line1", state: "Connected", endpoint: "opc.tcp://10.0.5.12:4840", differs: true, transactions: 1, failures: 2 });
  });

  // A tile counts the transactions with Overclock where it counts the
  // transactions: from what runs when the station runs, from the file
  // otherwise. Tried with a file saying 2 and a running station with 1 of 2
  // (the file's count must not win), with the same file never applied (2),
  // and with what runs alone (1). Risk: a tile promising the PLC is polled
  // harder, or not, than it really is.
  it("counts the transactions with Overclock as it counts the transactions", () => {
    const load = live("Linea1").transactions[0];
    const running: StationSnapshot = { ...live("Linea1"), transactions: [load, { ...load, name: "Fast", overclockMs: 10 }] };
    const applied = file("line1", { name: "Linea1", online: "Linea1", overclocked: 2 });

    expect(tiles(snapshot(running), list(applied))[0].overclocked).toBe(1);
    expect(tiles(snapshot(), list(applied))[0].overclocked).toBe(2);
    expect(tiles(snapshot(running), null)[0].overclocked).toBe(1);
  });

  // A station that runs is shown even to someone who may not read the files,
  // keyed by its name. Risk: a running station that disappears from the
  // dashboard for that reader.
  it("still shows what runs to whoever cannot read the files, keyed by name", () => {
    expect(tiles(snapshot(live("Linea1")), null).map((tile) => [tile.key, tile.state])).toEqual([["Linea1", "Connected"]]);
  });

  // A running station whose file was deleted is marked as such. Risk: a
  // station that runs with no file behind it going unnoticed.
  it("marks a running station whose file was deleted", () => {
    const gone = file("line1", { name: "Linea1", online: "Linea1", onDisk: false });

    expect(tiles(snapshot(live("Linea1")), list(gone))[0].fileGone).toBe(true);
  });

  // A file that will not open is told apart from any other problem, whether its
  // station runs or not. Risk: a running station with nothing behind it that it
  // can be changed from, and no sign of it on its tile.
  it("marks a station whose file will not open", () => {
    const unreadable = { errors: [{ path: "$", code: "config.file.unreadable", message: "" }] };

    expect(tiles(null, list(file("line1", unreadable)))[0].unreadable).toBe(true);
    expect(tiles(snapshot(live("Linea1")), list(file("line1", { name: null, online: "Linea1", differs: null, ...unreadable })))[0].unreadable).toBe(true);
    expect(tiles(null, list(file("line1", { errors: [{ path: "Name", code: "other", message: "" }] })))[0].unreadable).toBe(false);
  });

  // A file that holds no station name is shown under its file name and
  // flagged as unnamed. Risk: a tile with a blank title that cannot be told
  // from another.
  it("falls back to the file name for a file that holds no station name", () => {
    expect(tiles(null, list(file("broken", { name: null })))[0]).toMatchObject({ name: "broken", named: false });
  });

  // Rule: tiles sort by name as people count, ignoring case. Risk: Linea10
  // listed between Linea1 and Linea2.
  it("sorts by name the way people count", () => {
    const names = tiles(null, list(file("Linea10"), file("linea2"), file("Linea1"))).map((tile) => tile.name);

    expect(names).toEqual(["Linea1", "linea2", "Linea10"]);
  });
});

// A station's page offers to apply its file only where that changes what
// runs and the file is fit to run: a file never applied or different from
// what runs, with no known problems and approved where that takes a second
// person. A file with problems is held back
// whatever runs, one that is what runs has nothing to apply, and a station
// with no file to apply - deleted, only running, or from a single-file
// configuration - offers nothing. Risk: an operator restarting a station for
// nothing, applying a file the server can only refuse, or offered a button
// that cannot work.
describe("applyState", () => {
  const one = (summary: StationSummary, running: StationSnapshot[] = []) => tiles(snapshot(...running), { stations: [summary] })[0];
  const problems = { errors: [{ path: "Name", code: "", message: "" }] };

  // A file without problems is ready to apply when it never ran or differs
  // from what runs. Risk: a change saved that the page will not let go online.
  it("is ready for a file never applied or different from what runs", () => {
    expect(applyState(one(file("line1")))).toBe("ready");
    expect(applyState(one(file("line1", { name: "Linea1", online: "Linea1", differs: true }), [live("Linea1")]))).toBe("ready");
  });

  // A file with problems is held back, whether a station runs from it or
  // not. Risk: an operator sent to a refusal the page could have foreseen.
  it("holds back a file with problems, applied or not", () => {
    expect(applyState(one(file("line1", problems)))).toBe("problems");
    expect(applyState(one(file("line1", { name: "Linea1", online: "Linea1", differs: true, ...problems }), [live("Linea1")]))).toBe("problems");
  });

  // A file that waits for a second person is held apart from one ready to
  // apply, and is ready once somebody has approved it. Its problems come
  // first, since mending one makes another text, and a file that is what runs
  // has nothing to approve. Risk: an Apply that can only be refused, or an
  // approval asked for a text about to change.
  it("holds a file that waits for an approval until it is given", () => {
    const waiting = { savedBy: ["ada"], byKey: false, given: null };
    const approved = { savedBy: ["ada"], byKey: false, given: { by: "grace", at: "2026-12-23T10:00:00Z" } };
    const running = { name: "Linea1", online: "Linea1" };

    expect(applyState(one(file("line1", { approval: waiting })))).toBe("unapproved");
    expect(applyState(one(file("line1", { ...running, differs: true, approval: waiting }), [live("Linea1")]))).toBe("unapproved");
    expect(applyState(one(file("line1", { approval: approved })))).toBe("ready");
    expect(applyState(one(file("line1", { approval: waiting, ...problems })))).toBe("problems");
    expect(applyState(one(file("line1", { ...running, differs: false, approval: waiting }), [live("Linea1")]))).toBe("applied");
  });

  // A file that is what already runs has nothing to apply. Risk: a station
  // restarted for nothing, its runs cut short.
  it("has nothing to apply where the file is what runs", () => {
    expect(applyState(one(file("line1", { name: "Linea1", online: "Linea1", differs: false }), [live("Linea1")]))).toBe("applied");
  });

  // Without a file to apply - deleted, or
  // never read - nothing is offered. Risk: a button that can only fail.
  it("offers nothing without a file to apply", () => {
    expect(applyState(one(file("line1", { name: "Linea1", online: "Linea1", onDisk: false }), [live("Linea1")]))).toBeNull();
    expect(applyState(tiles(snapshot(live("Linea1")), null)[0])).toBeNull();
  });
});

describe("hostOf", () => {
  // The host of an endpoint is its address and port, with an IPv6 address
  // kept in brackets and the path dropped. Risk: a tile showing a truncated
  // IPv6 address or a long URL.
  it("keeps the address and port of an endpoint", () => {
    expect(hostOf("opc.tcp://10.0.5.12:4840/Plc")).toBe("10.0.5.12:4840");
    expect(hostOf("opc.tcp://[fd00::5]:4840")).toBe("[fd00::5]:4840");
  });

  // An endpoint that is empty or missing has no host to show. Risk: a draft
  // station shown with a made-up or broken address.
  it("says nothing for a draft with no address yet", () => {
    expect(hostOf("")).toBeNull();
    expect(hostOf(null)).toBeNull();
  });
});
