import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { versions } from "../route";
import { StationPage } from "../StationPage";
import type { StationDetail, Tile } from "../stations";
import { json, serve, show } from "../testing";
import type { VersionSummary } from "./versions";

const tile: Tile = {
  key: "press-4",
  name: "Press 4",
  named: true,
  endpoint: null,
  state: "Connected",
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

const detail: StationDetail = { id: "press-4", offline: '{"name":"Press 4"}', stamp: "v1", errors: [], warnings: [], online: '{"name":"Press 4"}' };

const list: VersionSummary[] = [
  { number: 3, origin: { at: "2026-12-23T10:00:00Z", by: "Elena", reason: "Back to the old recipe", from: 1, approvedBy: null }, online: true },
  { number: 2, origin: null, online: false },
  { number: 1, origin: { at: "2026-12-22T10:00:00Z", by: "Marco", reason: "First start", from: null, approvedBy: "Paola" }, online: false },
];

const readMs = (path: string, version: string, other: string) => ({ path, version, other });

// The station's versions as the studio serves them, shown to an account that may, or may
// not, change what runs.
function open(applies: boolean, compared: unknown = { online: [], offline: [] }) {
  const fetch = serve({
    "GET /api/stations/press-4": () => json(detail),
    "GET /api/stations/press-4/compare": () => json({ differences: [] }),
    "GET /api/stations/press-4/versions": () => json({ versions: list }),
    "GET /api/stations/press-4/versions/1": () => json({ number: 1, text: '{"name":"Press 4"}' }),
    "GET /api/stations/press-4/versions/3": () => json({ number: 3, text: '{"name":"Press 4"}' }),
    "GET /api/stations/press-4/versions/1/compare": () => json(compared),
    "GET /api/stations/press-4/versions/3/compare": () => json(compared),
    "POST /api/stations/press-4/versions/1/apply": () => json({ version: 4, errors: [], warnings: [] }),
  });
  const go = vi.fn();
  show(
    <StationPage
      station="press-4"
      tile={tile}
      loaded
      readsFiles
      editable={false}
      applies={applies}
      approves={false}
      me="ada"
      operates={false}
      revision="1"
      inside={versions}
      go={go}
      onChanged={() => {}}
    />,
  );
  return { fetch, go };
}

describe("OpenVersions", () => {
  // Each version is listed as the studio gives them, with why and by whom it
  // was applied, the version it was made from, who approved it, and which one
  // runs; one whose file will not open is listed too, says so, and opens
  // nothing. Risk: somebody going back to the wrong version, or a damaged one
  // vanishing from the history.
  it("lists every version, the one that runs and the one that will not open", async () => {
    open(true);

    const running = (await screen.findByRole("button", { name: "Version 3" })).closest("tr")!;
    expect(within(running).getByText("Running")).toBeTruthy();
    expect(within(running).getByText("Back to the old recipe")).toBeTruthy();
    expect(within(running).getByText("From version 1")).toBeTruthy();
    expect(within(running).getByText("Elena")).toBeTruthy();
    const first = screen.getByRole("button", { name: "Version 1" }).closest("tr")!;
    expect(within(first).queryByText("Running")).toBeNull();
    expect(within(first).getByText("Approved by Paola")).toBeTruthy();
    expect(screen.getByText("This version's file cannot be opened.")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Version 2" })).toBeNull();
  });

  // A version is set beside what runs first, and beside the file when asked,
  // with the version always on the side of what would come. Risk: somebody
  // reading the change the wrong way round, or taking the file's differences
  // for those of what runs.
  it("compares a version with what runs, then with the file", async () => {
    open(true, { online: [readMs("Timeouts.ReadMs", "111", "222")], offline: [readMs("Timeouts.ReadMs", "111", "333")] });
    fireEvent.click(await screen.findByRole("button", { name: "Version 1" }));

    const dialog = await screen.findByRole("dialog", { name: "Version 1" });
    const cells = async () => (await within(dialog).findAllByRole("cell")).map((cell) => cell.textContent).slice(1);
    expect(await cells()).toEqual(["222", "111"]);
    expect(
      within(dialog)
        .getAllByRole("columnheader")
        .map((head) => head.textContent),
    ).toEqual(["Field", "Running", "Version 1"]);
    fireEvent.click(within(dialog).getByRole("radio", { name: "On disk" }));
    expect(await cells()).toEqual(["333", "111"]);
  });

  // Going back to a version asks for a reason, sends it with the version
  // chosen, and then opens the station's page, where how it runs is seen.
  // Risk: a change to the plant with no reason in the audit log, another
  // version applied than the one read, or nobody watching the station start.
  it("goes back to a version with a reason, then opens the station", async () => {
    const { fetch, go } = open(true);
    fireEvent.click(await screen.findByRole("button", { name: "Version 1" }));
    fireEvent.click(await screen.findByRole("button", { name: "Go back to this version" }));

    const asking = await screen.findByRole("dialog", { name: "Press 4: go back to version 1" });
    const confirm = within(asking).getByRole<HTMLButtonElement>("button", { name: "Go back to this version" });
    expect(confirm.disabled).toBe(true);
    fireEvent.change(within(asking).getByRole("textbox"), { target: { value: "Scrap since this morning" } });
    fireEvent.click(confirm);

    await waitFor(() => expect(go).toHaveBeenCalledWith("press-4"));
    const sent = fetch.mock.calls.find(([path]) => path === "/api/stations/press-4/versions/1/apply");
    expect(sent?.[1]?.body).toBe(JSON.stringify({ reason: "Scrap since this morning" }));
  });

  // The way back is offered only where it changes something and to whoever may
  // change what runs: never for the version that runs, never to an account
  // that only reads. Risk: a version made for nothing, or a button that can
  // only be refused.
  it.each([
    { applies: true, version: "Version 3" },
    { applies: false, version: "Version 1" },
  ])("offers no way back to $version when applies is $applies", async ({ applies, version }) => {
    open(applies);
    fireEvent.click(await screen.findByRole("button", { name: version }));

    expect(await screen.findByText("This version and the running configuration are identical.")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Go back to this version" })).toBeNull();
  });
});
