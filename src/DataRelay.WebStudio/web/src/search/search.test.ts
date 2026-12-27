import { expect, test } from "vitest";
import type { Catalog } from "../catalog";
import { arrived, goesOn, progress, proposed, waitingRanges, type FoundDevice, type Search, type SearchSource } from "./search";

const source = (parts: Partial<SearchSource>): SearchSource => ({
  kind: "Network",
  name: "n",
  interface: null,
  done: 0,
  total: 0,
  found: 0,
  obstacle: null,
  ...parts,
});

const searchOf = (parts: Partial<Search>): Search => ({ state: "Running", started: "1", sources: [], trying: null, devices: [], leftOut: false, ...parts });

const range = (name: string) => source({ kind: "Range", name });

// The first search seen brings its ranges beside those kept; read again it
// does not, nor does a later one, whoever began it, and none to show leaves
// what was shown. Risk: a range taken away that comes back, a repeated search
// that skips a range, or a community typed here sent to addresses somebody
// else chose meanwhile.
test("only the first search seen brings its ranges", () => {
  const first = arrived({ search: null, ranges: ["mine"] }, searchOf({ sources: [range("theirs"), source({})] }));
  expect(first.ranges).toEqual(["mine", "theirs"]);
  expect(arrived({ ...first, ranges: [] }, first.search).ranges).toEqual([]);
  expect(arrived(first, searchOf({ started: "2", sources: [range("others")] })).ranges).toEqual(["mine", "theirs"]);
  expect(arrived(first, null)).toBe(first);
});

// The ranges the search does not go through wait, and go on by themselves
// only after a search that came to its end. Risk: a search a person stopped
// that begins again by itself, or a range left waiting.
test("waiting ranges go on only after a search that ended by itself", () => {
  const of = (state: Search["state"], ranges = ["a", "b"]) => ({ search: searchOf({ state, sources: [range("a")] }), ranges });
  expect(waitingRanges(of("Running"))).toEqual(["b"]);
  expect(goesOn(of("Finished"))).toBe(true);
  expect(goesOn(of("OutOfTime"))).toBe(true);
  expect(goesOn(of("Running"))).toBe(false);
  expect(goesOn(of("Stopped"))).toBe(false);
  expect(goesOn(of("Failed"))).toBe(false);
  expect(goesOn(of("Finished", ["a"]))).toBe(false);
  expect(goesOn({ search: null, ranges: ["a"] })).toBe(false);
});

// The share counts the addresses of networks and ranges together and nothing
// else. Risk: a bar that stands still or is full while addresses are left.
test("progress counts the addresses alone", () => {
  expect(progress(null)).toBe(0);
  expect(progress(searchOf({}))).toBe(0);
  expect(progress(searchOf({ state: "Finished" }))).toBe(1);
  const sources = [source({ done: 10, total: 100 }), source({ kind: "Range", done: 40, total: 100 }), source({ kind: "Link", done: 5, total: 5 })];
  expect(progress(searchOf({ sources }))).toBe(0.25);
});

// A device fills in the address and port where the station's own protocol
// answered, or its address alone. Risk: a station pointed at the port of
// another protocol.
test("a device proposes where the station's protocol answered", () => {
  const known = { protocols: [{ name: "p", controllers: ["c"] }] } as unknown as Catalog;
  const device = { controller: "c", name: null, address: "10.0.0.1", answers: [{ protocol: "other", address: "10.0.0.1", port: 1 }] } as unknown as FoundDevice;
  expect(proposed(known, device)).toEqual({ name: "", controller: "c", address: "10.0.0.1" });
  const answering = { ...device, name: "plc", answers: [...device.answers, { protocol: "p", address: "10.0.0.2", port: 4841, offered: {} }] };
  expect(proposed(known, answering)).toEqual({ name: "plc", controller: "c", address: "10.0.0.2:4841" });
});
