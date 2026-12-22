import type { Program } from "./model";

// Null switches it off, and takes the key out of the file rather than
// writing a null, so a program without Overclock reads as one never given it.
export function withOverclock(program: Program, interval: number | null): Program {
  if (interval === null) {
    const rest = { ...program };
    delete rest.overclock;
    return rest;
  }
  return { ...program, overclock: interval };
}

// Switching Overclock on starts at the second fastest of the intervals the
// station's protocol offers, or at the only one: fast enough to be worth
// it, without the heaviest load of the fastest. Null when it offers none.
export function firstInterval(offered: readonly number[]): number | null {
  const sorted = [...offered].sort((a, b) => a - b);
  return sorted[1] ?? sorted[0] ?? null;
}

// The intervals to choose from: those offered, in order, and the one the
// program holds even when it is not offered, so that it shows, chosen, until
// changed; none offered while the catalog is unknown.
export function intervalsShown(offered: readonly number[] | null, held: number | null): number[] {
  const all = new Set(offered ?? []);
  if (held !== null) {
    all.add(held);
  }
  return [...all].sort((a, b) => a - b);
}

// How many reads a second the PLC answers at one interval, whatever the number
// of transactions sharing it: the session sends one read per interval for all.
export function readsPerSecond(interval: number): number {
  return Math.round(1000 / interval);
}
