import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { StationPage } from "./StationPage";
import type { StationDetail, Tile } from "./stations";
import { json, serve, show } from "./testing";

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
  transactions: 0,
  overclocked: 0,
  failures: 0,
  live: null,
};

describe("StationPage", () => {
  // The station's page lists what validation warns about in the station
  // itself, as the studio says it, under a heading of its own; a warning
  // about one of its transactions is left to that transaction's editor.
  // Risk: warnings the server works out that reach nobody, or each shown
  // twice.
  it("shows the station's own warnings", async () => {
    const detail: StationDetail = {
      id: "press-4",
      offline: JSON.stringify({ name: "Press 4", transactions: [] }),
      stamp: "v1",
      errors: [],
      warnings: [
        { path: "Name", code: "test.unknown", message: "Nobody reads this station." },
        { path: "Transactions[0].Name", code: "test.unknown", message: "Nobody reads this transaction." },
      ],
      online: null,
    };
    serve({
      "GET /api/stations/press-4": () => json(detail),
      "GET /api/stations/press-4/compare": () => json({ differences: [] }),
    });
    show(
      <StationPage
        station="press-4"
        tile={tile}
        loaded
        readsFiles
        editable={false}
        applies={false}
        approves={false}
        me="ada"
        operates={false}
        revision="1"
        inside={null}
        go={() => {}}
        onChanged={() => {}}
      />,
    );

    expect(await screen.findByText("1 warning; it does not stop the station:")).toBeTruthy();
    expect(screen.getByText(/Nobody reads this station\./)).toBeTruthy();
    expect(screen.queryByText(/Nobody reads this transaction\./)).toBeNull();
  });
});
