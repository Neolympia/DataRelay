import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { I18nProvider } from "./i18n";
import { StationPage } from "./StationPage";
import type { DraftApproval, StationDetail, Tile } from "./stations";
import { json, serve, show } from "./testing";

const offline = '{"name":"Press 4","timeouts":{"readMs":200}}';
const detail: StationDetail = { id: "press-4", offline, stamp: "saved", errors: [], warnings: [], online: '{"name":"Press 4"}' };

const tile = (approval: DraftApproval): Tile => ({
  key: "press-4",
  name: "Press 4",
  named: true,
  endpoint: null,
  state: "Connected",
  differs: true,
  fileGone: false,
  hasFile: true,
  unreadable: false,
  problems: 0,
  approval,
  transactions: 0,
  overclocked: 0,
  failures: 0,
  live: null,
});

// The station's page for grace, who may edit, apply and approve, over a file with one
// difference from what runs; the comparison's stamp changes at each read, as it does when
// somebody goes on saving.
function open(approval: DraftApproval, answers: () => Response = () => json({ errors: [], warnings: [] })) {
  let reads = 0;
  const fetch = serve({
    "GET /api/stations/press-4": () => json(detail),
    "GET /api/stations/press-4/compare": () => json({ differences: [{ path: "Timeouts.ReadMs", online: null, offline: "200" }], stamp: `compared ${++reads}` }),
    "POST /api/stations/press-4/approve": answers,
    "POST /api/stations/press-4/apply": answers,
    "PUT /api/stations/press-4?stamp=saved": () => json({ stamp: "saved", errors: [] }),
  });
  const onChanged = vi.fn();
  const page = (revision: string) => (
    <StationPage
      station="press-4"
      tile={tile(approval)}
      loaded
      readsFiles
      editable
      applies
      approves
      me="grace"
      operates={false}
      revision={revision}
      inside={null}
      go={() => {}}
      onChanged={onChanged}
    />
  );
  const { rerender } = show(page("1"));
  // The file and its comparison read again, as after somebody else's save.
  const readAgain = async () => {
    const before = reads;
    rerender(<I18nProvider>{page("2")}</I18nProvider>);
    await waitFor(() => expect(reads).toBe(before + 1));
    await act(() => new Promise((settled) => setTimeout(settled, 0)));
  };
  const sent = (path: string) => fetch.mock.calls.filter(([asked]) => asked === path).map(([, init]) => init?.body);
  return { sent, onChanged, readAgain };
}

const review = () => screen.findByRole<HTMLButtonElement>("button", { name: "Review and approve" });

describe("A station's approval on its page", () => {
  // Somebody who did not save the file approves it from the window that shows
  // what it would change, and the approval names the text that window opened
  // on, even when the file is read again behind it. Until it is given the page
  // offers no Apply, which could only be refused. Risk: an approval of what
  // nobody looked at.
  it("is given in the comparison, for the text compared", async () => {
    const { sent, onChanged, readAgain } = open({ savedBy: ["ada"], byKey: false, given: null });
    expect(await screen.findByText("Waiting for approval by somebody other than ada.")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Apply" })).toBeNull();
    await waitFor(async () => expect((await review()).disabled).toBe(false));
    fireEvent.click(await review());

    const window = await screen.findByRole("dialog", { name: "Press 4: running and on disk" });
    expect(within(window).getByRole("cell", { name: "200" })).toBeTruthy();
    await readAgain();
    fireEvent.click(within(window).getByRole("button", { name: "Approve" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(sent("/api/stations/press-4/approve")).toEqual([JSON.stringify({ stamp: "compared 1" })]);
    expect(onChanged).toHaveBeenCalled();
  });

  // A refused approval is said in its window, which then approves nothing
  // more: what it shows is no longer the file. Opened again, it is on the file
  // as read since. Risk: a second click that approves a text other than the
  // one in sight, or a refusal taken for an approval.
  it("says why it was refused, and starts again from the file as it is now", async () => {
    const refusal = { errors: [{ path: "$", code: "config.edit.comparedMeanwhile", message: "" }], warnings: [] };
    const { sent } = open({ savedBy: ["ada"], byKey: false, given: null }, () => json(refusal, 409));
    await waitFor(async () => expect((await review()).disabled).toBe(false));
    fireEvent.click(await review());
    const approve = () => within(screen.getByRole("dialog")).getByRole<HTMLButtonElement>("button", { name: "Approve" });
    fireEvent.click(approve());

    expect(await within(screen.getByRole("dialog")).findByText(/has been saved again since you compared it/)).toBeTruthy();
    expect(approve().disabled).toBe(true);
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Close" }));
    fireEvent.click(await review());
    fireEvent.click(approve());

    await waitFor(() => expect(sent("/api/stations/press-4/approve")).toEqual(["compared 1", "compared 2"].map((stamp) => JSON.stringify({ stamp }))));
  });

  // Whoever saved the file is not offered to approve it, and still compares
  // it. Risk: a button that can only be refused, or somebody led to believe
  // their own word is enough.
  it("is not offered to whoever saved the file", async () => {
    open({ savedBy: ["ada", "grace"], byKey: false, given: null });

    expect(await screen.findByText("Waiting for approval by somebody other than ada or grace.")).toBeTruthy();
    expect(await screen.findByRole("button", { name: "Compare" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Review and approve" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Apply" })).toBeNull();
  });

  // A file nobody is known to have saved, or one a service's key saved, can be
  // approved by nobody, so the page offers to save it again as it is, which
  // gives it an author. Risk: a station that can never be applied again
  // without a change made for the sake of it, or an approval offered that the
  // studio then refuses.
  it.each([
    { savedBy: null, byKey: false, given: null },
    { savedBy: ["robot"], byKey: true, given: null },
  ])("starts with saving the file again when no person answers for it", async (approval) => {
    const { sent } = open(approval);
    fireEvent.click(await screen.findByRole("button", { name: "Save it again" }));

    await waitFor(() => expect(sent("/api/stations/press-4?stamp=saved")).toHaveLength(1));
    expect(JSON.parse(sent("/api/stations/press-4?stamp=saved")[0] as string)).toEqual(JSON.parse(offline));
    expect(screen.queryByRole("button", { name: "Review and approve" })).toBeNull();
  });

  // Once approved, the page says by whom and offers to apply. Risk: somebody
  // at the line who does not know the change may go online.
  it("leaves the file ready to apply, and says who gave it", async () => {
    open({ savedBy: ["ada"], byKey: false, given: { by: "paola", at: "2026-12-23T10:00:00Z" } });

    expect(await screen.findByText(/^Approved by paola, /)).toBeTruthy();
    expect(screen.getByRole("button", { name: "Apply" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Review and approve" })).toBeNull();
  });
});

describe("Applying a station from its page", () => {
  const approved = { savedBy: ["ada"], byKey: false, given: { by: "paola", at: "2026-12-23T10:00:00Z" } };
  const apply = async () => {
    const button = await screen.findByRole<HTMLButtonElement>("button", { name: "Apply" });
    await waitFor(() => expect(button.disabled).toBe(false));
    fireEvent.click(button);
    const window = await screen.findByRole("dialog");
    fireEvent.change(within(window).getByRole("textbox"), { target: { value: "Shorter wait" } });
    return window;
  };

  // What is applied is the file the page showed as the window opened, named by
  // its stamp, even when the file is read again behind the window. Risk: what
  // somebody else saved while a reason was being typed going onto the plant
  // under the name of whoever typed it.
  it("names the file that was in sight", async () => {
    const { sent, readAgain } = open(approved);
    const window = await apply();
    await readAgain();
    fireEvent.click(within(window).getByRole("button", { name: "Apply" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(sent("/api/stations/press-4/apply")).toEqual([JSON.stringify({ reason: "Shorter wait", stamp: "compared 1" })]);
  });

  // Refused because the file was saved again, the window says so and the page
  // reads the file as it is now, so the next try is on that one. Risk: a page
  // left on the old file, whose every try is refused.
  it("reads the file again when it was saved since", async () => {
    const refusal = { errors: [{ path: "$", code: "config.edit.comparedMeanwhile", message: "" }], warnings: [] };
    const { sent, onChanged } = open(approved, () => json(refusal, 409));
    const window = await apply();
    fireEvent.click(within(window).getByRole("button", { name: "Apply" }));

    expect(await within(window).findByText(/has been saved again since you compared it/)).toBeTruthy();
    expect(onChanged).toHaveBeenCalled();
    fireEvent.click(within(window).getByRole("button", { name: "Cancel" }));
    fireEvent.click(within(await apply()).getByRole("button", { name: "Apply" }));

    await waitFor(() =>
      expect(sent("/api/stations/press-4/apply").map((body) => (JSON.parse(body as string) as { stamp: string }).stamp)).toEqual(["compared 1", "compared 2"]),
    );
  });
});
