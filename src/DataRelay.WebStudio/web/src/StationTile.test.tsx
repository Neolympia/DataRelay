import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { Tile } from "./stations";
import { StationTile } from "./StationTile";
import { show } from "./testing";

const tile: Tile = {
  key: "press-4",
  name: "Press 4",
  named: true,
  endpoint: null,
  state: "NotApplied",
  differs: false,
  fileGone: false,
  hasFile: true,
  unreadable: false,
  problems: 0,
  approval: null,
  transactions: 2,
  overclocked: 1,
  failures: 0,
  live: null,
};

describe("StationTile", () => {
  // The short counts on a tile, "2 TX" and "1 OC", are marked never to be
  // translated, since TX and OC are the abbreviations of transaction and
  // Overclock in every language; the whole words shown on pointing at them
  // are not, so a reader in another language still gets them in theirs.
  // Risk: an abbreviation turned into a word of the reader's language by a
  // translator, or the whole words left untranslated with it.
  it.each([
    ["2 TX", "2 transactions"],
    ["1 OC", "1 transaction with Overclock"],
  ])("leaves %s as it is and its whole words to translate", (short, whole) => {
    show(<StationTile tile={tile} />);
    expect(screen.getByText(short).closest('[translate="no"]')).not.toBeNull();
    expect(screen.getByTitle(whole).closest('[translate="no"]')).toBeNull();
  });

  // A station whose saved file waits for a second person says so on its tile,
  // and stops once it is approved. Risk: whoever could approve it never
  // knowing there is something to approve.
  it("says that its file waits for an approval", () => {
    const { unmount } = show(<StationTile tile={{ ...tile, approval: { savedBy: ["ada"], byKey: false, given: null } }} />);
    expect(screen.getByText("Waiting for approval")).toBeTruthy();
    unmount();
    show(<StationTile tile={{ ...tile, approval: { savedBy: ["ada"], byKey: false, given: { by: "grace", at: "2026-12-23T10:00:00Z" } } }} />);
    expect(screen.queryByText("Waiting for approval")).toBeNull();
  });

  // The station's name on its tile is the name its integrator gave, never
  // translated. Risk: a station called "Press 4" shown as "Pressa 4" to one
  // reader and "Press 4" to another, so the two no longer find the same one.
  it("leaves the station's name as it is", () => {
    show(<StationTile tile={tile} />);
    expect(screen.getByText("Press 4").closest('[translate="no"]')).not.toBeNull();
  });
});
