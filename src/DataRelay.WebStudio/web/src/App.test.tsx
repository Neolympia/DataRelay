import { act, screen } from "@testing-library/react";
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
  });
});
