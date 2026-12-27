import { read, send } from "../access";
import type { Catalog } from "../catalog";
import { protocolFor } from "../catalog";

// The search of devices as /api/search tells it, shared by everybody who
// looks at it.
export type SearchState = "Running" | "Finished" | "Stopped" | "Failed" | "OutOfTime";

type SearchSourceKind = "Network" | "Range" | "Neighbours" | "Link";

export type DeviceState = "Ready" | "Used" | "NoAddress" | "OutsideNetworks" | "ProtocolOff" | "Untried";

// Label is the key of a few words that say the obstacle, code that of the
// sentence that says what it takes; message is that sentence in English.
type Obstacle = { code: string; label: string; message: string };

// Name is the network, the range's two addresses or the probe, empty for the
// neighbours.
export type SearchSource = {
  kind: SearchSourceKind;
  name: string;
  interface: string | null;
  done: number;
  total: number;
  found: number;
  obstacle: Obstacle | null;
};

// A protocol's server that answered at an address, with the choices it
// offers for each field of the protocol's section whose choices depend on
// the server, by its key.
export type SearchAnswer = { protocol: string; address: string; port: number; offered: Record<string, string[]> };

// Whatever the device did not say is null.
export type FoundDevice = {
  controller: string;
  model: string | null;
  orderNumber: string | null;
  firmware: string | null;
  name: string | null;
  address: string | null;
  otherAddresses: string[];
  mac: string | null;
  neighbourOf: string | null;
  neighbourPort: string | null;
  probes: string[];
  answers: SearchAnswer[];
  state: DeviceState;
  station: string | null;
};

export type Search = {
  state: SearchState;
  started: string;
  sources: SearchSource[];
  trying: { address: string; piece: string } | null;
  devices: FoundDevice[];
  // More was seen than a search keeps, so a device may be missing.
  leftOut: boolean;
};

// What was typed for each probe, by its name and then by its fields' keys.
export type ProbeFields = Record<string, Record<string, string>>;

// A range goes by the name the server gives its source.
export const rangeName = (first: string, last: string) => `${first} - ${last}`;

function askedRange(name: string) {
  const [first, last] = name.split(" - ");
  return { first, last };
}

export const searches = {
  read: () => read<{ search: Search | null }>("/api/search"),
  // Began is false while one runs: that one is everybody's, and goes on.
  start: (ranges: string[], fields: ProbeFields) => send<{ began: boolean }>("/api/search", { ranges: ranges.map(askedRange), fields }),
  stop: () => send<{ search: Search | null }>("/api/search/stop"),
  // What answers at an address typed by hand, through the protocol named.
  knock: (protocol: string, address: string) => send<{ answer: SearchAnswer | null }>("/api/search/knock", { protocol, address }),
};

// What the window shows: the search, and the ranges the next one is asked.
export type Searching = { search: Search | null; ranges: string[] };

// The search found when the window opens brings its ranges, so that repeating
// it goes where it went, whoever began it. One begun later does not: somebody
// else's ranges would join this person's while they type what the probes ask,
// a password of reading among it, and the next search would send it there.
// Results that are no longer kept stay as they were shown.
export function arrived(before: Searching, search: Search | null): Searching {
  if (search === null) {
    return before;
  }
  if (before.search !== null) {
    return { ...before, search };
  }
  const brought = search.sources.filter((source) => source.kind === "Range").map((source) => source.name);
  return { search, ranges: [...new Set([...before.ranges, ...brought])] };
}

// The ranges the search shown does not go through: they wait for the next.
export function waitingRanges({ search, ranges }: Searching): string[] {
  const gone = new Set(search?.sources.filter((source) => source.kind === "Range").map((source) => source.name));
  return ranges.filter((name) => !gone.has(name));
}

// Whether waiting ranges are searched now without being asked again: where
// the search came to its end, not where a person stopped it.
export function goesOn(searching: Searching): boolean {
  const state = searching.search?.state;
  return (state === "Finished" || state === "OutOfTime") && waitingRanges(searching).length > 0;
}

// How much of the addresses was gone through, from 0 to 1; the cables and
// the neighbours have none of their own.
export function progress(search: Search | null): number {
  const byAddress = search?.sources.filter((source) => source.kind === "Network" || source.kind === "Range") ?? [];
  const total = byAddress.reduce((sum, source) => sum + source.total, 0);
  const done = byAddress.reduce((sum, source) => sum + source.done, 0);
  if (total === 0) {
    return search?.state === "Finished" ? 1 : 0;
  }
  return done / total;
}

// What a found device fills in for a new station: the address where the
// protocol the station will use answered, with its port.
export function proposed(known: Catalog, device: FoundDevice): { name: string; controller: string; address: string } {
  const protocol = protocolFor(known, device.controller);
  const answer = device.answers.find((each) => each.protocol === protocol?.name);
  return { name: device.name ?? "", controller: device.controller, address: answer ? `${answer.address}:${answer.port}` : (device.address ?? "") };
}

// What tells a device from the others of one search.
export const deviceKey = (device: FoundDevice) => device.mac ?? device.address ?? `${device.name} ${device.neighbourOf} ${device.neighbourPort}`;
