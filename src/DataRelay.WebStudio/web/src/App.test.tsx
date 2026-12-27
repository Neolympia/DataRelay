import { act, screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import App from "./App";
import { json, serve, show } from "./testing";

describe("App", () => {
  // A page opened while the studio does not answer says so, and asks again
  // every 3 seconds until it does, then shows what the studio says. Risk: a
  // black page during a restart of the service, left so until somebody
  // reloads it.
  it("says the studio does not answer and asks again until it does", async () => {
    vi.useFakeTimers();
    let asked = 0;
    serve({
      "GET /api/access": () => {
        asked++;
        if (asked === 1) {
          throw new TypeError("Failed to fetch");
        }
        return json({ user: null, setupRequired: false });
      },
    });
    show(<App />);
    await act(() => vi.advanceTimersByTimeAsync(0));
    expect(screen.getByText(/DataRelay is not answering/)).toBeTruthy();

    await act(() => vi.advanceTimersByTimeAsync(2999));
    expect(asked).toBe(1);
    await act(() => vi.advanceTimersByTimeAsync(1));
    expect(asked).toBe(2);
    expect(screen.queryByText(/DataRelay is not answering/)).toBeNull();
    expect(screen.getByRole("heading", { name: "Sign in" })).toBeTruthy();
    vi.useRealTimers();
  });

  // Rule: a sign-out the studio could not make is said on the page, which
  // stays open as it is; one that succeeds opens the sign-in without it.
  // Tried with a studio that fails the first and makes the second. Risk: a
  // person who walks away from the computer believing the session closed.
  it("says when the session could not be closed", async () => {
    let asked = 0;
    const user = { name: "Mario", language: null, still: false, role: "Observer", grants: [], offer: [], capabilities: [], version: "1.0.0" };
    serve({
      "GET /api/access": () => json({ user: asked > 1 ? null : user, setupRequired: false }),
      "POST /api/access/sign-out": () => {
        asked++;
        return asked > 1 ? json({}) : json({ code: "x", message: "The disk is full." }, 500);
      },
    });
    const hands = userEvent.setup();
    const signOut = async () => {
      await hands.click(await screen.findByRole("button", { name: /Mario/ }));
      await hands.click(screen.getByRole("button", { name: "Sign out" }));
    };
    show(<App />);

    await signOut();
    expect((await screen.findByText(/still signed in/)).getAttribute("role")).toBe("alert");

    await signOut();
    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeTruthy();
    expect(screen.queryByText(/still signed in/)).toBeNull();
  });
});
