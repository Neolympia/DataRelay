import { act, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setStill } from "./motion";
import type { Tile } from "./stations";
import { StationTile } from "./StationTile";
import { show } from "./testing";
import { joltGap } from "./tileJolt";

const cause = "The PLC did not answer at 10.0.5.12";
const tile = (error: string | null): Tile => ({
  key: "press-4",
  name: "Press 4",
  named: true,
  endpoint: "opc.tcp://10.0.5.12:4840",
  state: "Waiting",
  differs: false,
  fileGone: false,
  hasFile: true,
  unreadable: false,
  problems: 0,
  approval: null,
  transactions: 2,
  overclocked: 0,
  failures: 0,
  live: { name: "press-4", address: "", status: "Waiting", since: "2026-01-01T00:00:00Z", lastConnectionError: error, warnings: [], transactions: [] },
});

// Lets time pass a frame at a time, past the longest gap and a whole jolt,
// and gives the copies drawn over the tile at the first frame that has any.
function firstJolt(container: HTMLElement): Element[] {
  for (let passed = 0; passed < joltGap.most + 55 * 10; passed += 55) {
    act(() => {
      vi.advanceTimersByTime(55);
    });
    const copies = [...container.querySelectorAll(".tile-jolt")];
    if (copies.length > 0) {
      return copies;
    }
  }
  return [];
}

describe("A lit station tile's jolt", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    vi.useRealTimers();
    setStill(false);
  });

  // A station that needs somebody jolts its tile at the latest once a gap
  // drawn between its least and its most has passed, on copies laid over
  // the tile, none holding another, and hidden from screen readers, so the
  // station's name and cause are read and found unchanged meanwhile, and the
  // copies go once it is over. Risk: a reader who hears garbled text, a link found twice, or
  // a tile left torn.
  it("jolts on copies hidden from readers, and leaves the tile whole", () => {
    const { container } = show(<StationTile tile={tile(cause)} />);
    const copies = firstJolt(container);

    expect(copies.length).toBeGreaterThan(0);
    expect(copies.every((copy) => copy.getAttribute("aria-hidden") === "true" && copy.querySelector("[id], .tile-jolt") === null)).toBe(true);
    expect(screen.getAllByText(cause).filter((each) => each.closest("[aria-hidden]") === null)).toHaveLength(1);
    expect(screen.getAllByRole("link")).toHaveLength(1);
    act(() => {
      vi.advanceTimersByTime(55 * 10);
    });
    expect(container.querySelector(".tile-jolt")).toBeNull();
  });

  // Only a lit tile jolts, and never on a page its person keeps still.
  // Risk: a healthy station that looks broken, or motion on a page that
  // was asked to keep still.
  it.each([
    ["a healthy station", null, false],
    ["a page kept still", cause, true],
  ])("does not jolt on %s", (_, error, still) => {
    setStill(still);
    const { container } = show(<StationTile tile={tile(error)} />);
    expect(firstJolt(container)).toEqual([]);
  });
});
