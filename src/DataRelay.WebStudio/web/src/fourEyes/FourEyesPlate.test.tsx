import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { json, serve, show } from "../testing";
import { FourEyesPlate } from "./FourEyesPlate";

const few = /With fewer than two, whoever of them saves a station has nobody to approve it\./;

describe("FourEyesPlate", () => {
  // With fewer than two people who can approve, the plate says so whether four
  // eyes are on or off, and with two it does not. Risk: an owner who turns them
  // on where nobody can approve what the only integrator saves, and learns it
  // at the line.
  it.each([
    { on: true, approvers: 1, said: true },
    { on: false, approvers: 0, said: true },
    { on: true, approvers: 2, said: false },
  ])("warns of $approvers who can approve, on: $on", async ({ on, approvers, said }) => {
    serve({ "GET /api/four-eyes": () => json({ on, approvers }) });
    show(<FourEyesPlate accounts={[]} changes />);

    expect(await screen.findByText(on ? "On" : "Off")).toBeTruthy();
    expect(screen.queryByText(few) !== null).toBe(said);
  });

  // An owner turns four eyes on after a question that says what changes, and
  // the plate then shows what the studio answered. Risk: a rule for the whole
  // plant changed by a stray click, or a plate that says On where it is not.
  it("is turned on by an owner, after a question", async () => {
    const fetch = serve({
      "GET /api/four-eyes": () => json({ on: false, approvers: 3 }),
      "POST /api/four-eyes/on": () => json({ on: true, approvers: 3 }),
    });
    show(<FourEyesPlate accounts={[]} changes />);
    fireEvent.click(await screen.findByRole("button", { name: "Turn on four eyes" }));
    const asking = screen.getByRole("dialog", { name: "Turn on four eyes?" });
    expect(fetch.mock.calls.some(([path]) => path === "/api/four-eyes/on")).toBe(false);
    fireEvent.click(within(asking).getByRole("button", { name: "Turn on four eyes" }));

    expect(await screen.findByText("On")).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByRole("button", { name: "Turn off four eyes" })).toBeTruthy();
  });

  // Whoever is not an owner reads whether four eyes are on, with no button.
  // Risk: an administrator offered what the studio refuses.
  it("only reads for whoever may not change it", async () => {
    serve({ "GET /api/four-eyes": () => json({ on: true, approvers: 3 }) });
    show(<FourEyesPlate accounts={[]} changes={false} />);

    expect(await screen.findByText("Only an Owner turns four eyes on or off.")).toBeTruthy();
    expect(screen.queryByRole("button")).toBeNull();
  });

  // A state that cannot be read is said, and a refused change leaves the state
  // as it was, with the reason. Risk: four eyes taken for off, or for changed,
  // when nobody knows.
  it("says what it could not read or change", async () => {
    serve({});
    const { unmount } = show(<FourEyesPlate accounts={[]} changes />);
    expect(await screen.findByText("Not read")).toBeTruthy();
    unmount();

    serve({ "GET /api/four-eyes": () => json({ on: true, approvers: 3 }) });
    show(<FourEyesPlate accounts={[]} changes />);
    fireEvent.click(await screen.findByRole("button", { name: "Turn off four eyes" }));
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Turn off four eyes" }));
    await waitFor(() => expect(screen.getByRole("alert")).toBeTruthy());
    expect(screen.getByText("On")).toBeTruthy();
  });
});
