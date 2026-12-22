import { describe, expect, it } from "vitest";
import type { Program } from "./model";
import { firstInterval, intervalsShown, readsPerSecond, withOverclock } from "./overclock";

const program: Program = { name: "Load", start: { event: { tag: { address: '"Load"."Go"' }, is: "RisingEdge" } }, steps: [] };

describe("Overclock in the program", () => {
  // Rule: the intervals to choose from are those the station's protocol
  // offers, in increasing order, with the one the program holds added when
  // it is not offered; none while the catalog is unknown, unless the program
  // holds one. Tried with 50, 5, 20, 10 offered and nothing held, with 10
  // held, with 7 held, and with the catalog unknown and nothing or 20 held.
  // Risk: a choice the protocol refuses on save, an offered one missing, or
  // a held interval that shows as nothing chosen and cannot be seen.
  it("offers the protocol's intervals and the one held", () => {
    expect(intervalsShown([50, 5, 20, 10], null)).toEqual([5, 10, 20, 50]);
    expect(intervalsShown([50, 5, 20, 10], 10)).toEqual([5, 10, 20, 50]);
    expect(intervalsShown([50, 5, 20, 10], 7)).toEqual([5, 7, 10, 20, 50]);
    expect(intervalsShown(null, null)).toEqual([]);
    expect(intervalsShown(null, 20)).toEqual([20]);
  });

  // Rule: switching Overclock on starts at the second fastest interval the
  // protocol offers, at the only one when it offers one, and at none when it
  // offers none. Tried with 50, 5, 20, 10, with 20 alone and with none.
  // Risk: an Overclock switched on at the heaviest load, or at an interval
  // the protocol refuses.
  it("starts at the second fastest interval offered", () => {
    expect(firstInterval([50, 5, 20, 10])).toBe(10);
    expect(firstInterval([20])).toBe(20);
    expect(firstInterval([])).toBeNull();
  });

  // Rule: switching Overclock on writes the interval and changes nothing
  // else of the program; choosing another interval writes that one;
  // switching it off removes the key, never leaving a null. Tried at 10,
  // then 50, then off. Risk: a file that keeps "overclock": null, or a start
  // lost on the way.
  it("is written on, changed and taken out of the file whole", () => {
    const on = withOverclock(program, 10);
    const slower = withOverclock(on, 50);
    const off = withOverclock(slower, null);

    expect(on).toEqual({ ...program, overclock: 10 });
    expect(slower).toEqual({ ...program, overclock: 50 });
    expect(off).toEqual(program);
    expect("overclock" in off).toBe(false);
  });

  // Rule: the reads a second are 1000 divided by the interval, rounded:
  // 200, 100, 50 and 20 for the four intervals, and 143 for a 7 written by
  // hand. Risk: an announced cost that is not the mechanism's.
  it("counts the reads a second from the interval", () => {
    expect([5, 10, 20, 50, 7].map(readsPerSecond)).toEqual([200, 100, 50, 20, 143]);
  });
});
