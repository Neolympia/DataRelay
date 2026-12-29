import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { read } from "./access";
import App from "./App";
import { json, serve, show } from "./testing";

const person = (name: string) => ({ name, language: null, still: false, role: "Observer", grants: [], offer: [], capabilities: [], version: "1.0.0" });

afterEach(() => {
  vi.useRealTimers();
  localStorage.clear();
});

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
    serve({
      "GET /api/access": () => json({ user: asked > 1 ? null : person("Mario"), setupRequired: false }),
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

  // Rule: a page open for somebody asks once a minute whether they are still
  // signed in, and is cleared for the sign-in as soon as nobody is. The asking
  // is marked as the page's own while nobody touches it, and not once somebody
  // typed or pointed since the last time. Risk: a service account's key left on
  // the screen of a shared computer for whoever comes next; a page left open
  // that keeps its session alive by asking; or a person signed out while typing.
  it("is cleared within a minute of the session's end", async () => {
    vi.useFakeTimers();
    let user: ReturnType<typeof person> | null = person("Mario");
    const fetch = serve({ "GET /api/access": () => json({ user, setupRequired: false }) });
    const minute = () => act(() => vi.advanceTimersByTimeAsync(60_000));
    const lastMarked = () => {
      const asked = fetch.mock.calls.filter(([path]) => path === "/api/access");
      return "X-DataRelay-Unattended" in (asked.at(-1)?.[1]?.headers ?? {});
    };
    show(<App />);
    await act(() => vi.advanceTimersByTimeAsync(0));
    screen.getByRole("button", { name: /Mario/ });

    await minute();
    expect(lastMarked()).toBe(true);
    fireEvent.keyDown(document.body, { key: "a" });
    await minute();
    expect(lastMarked()).toBe(false);
    await minute();
    expect(lastMarked()).toBe(true);
    screen.getByRole("button", { name: /Mario/ });

    user = null;
    await minute();
    screen.getByRole("heading", { name: "Sign in" });
    expect(screen.queryByRole("button", { name: /Mario/ })).toBeNull();
  });

  // Rule: the page looks at once who is signed in when another tab signs out or
  // in, when a call is refused for want of a session, and when the page is
  // looked at again. Tried with each, a minute never passing. Risk: a person who
  // signed out in one tab leaving what they were reading open in another.
  it.each<[string, () => void]>([
    ["another tab changed the session", () => window.dispatchEvent(new StorageEvent("storage", { key: "datarelay.session" }))],
    ["a call was refused", () => void read("/api/anything")],
    ["the page is looked at again", () => window.dispatchEvent(new Event("focus"))],
  ])("looks who is signed in at once when %s", async (_, happens) => {
    let user: ReturnType<typeof person> | null = person("Mario");
    serve({ "GET /api/access": () => json({ user, setupRequired: false }), "GET /api/anything": () => new Response("", { status: 401 }) });
    const listens = vi.spyOn(window, "addEventListener");
    show(<App />);
    await screen.findByRole("button", { name: /Mario/ });
    // The name is on the page a moment before the page listens: what happened in
    // between would be lost, and found out only at the next minute.
    await waitFor(() => expect(listens.mock.calls.map(([event]) => event)).toContain("focus"));
    listens.mockRestore();

    user = null;
    act(happens);

    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeTruthy();
  });

  // Rule: nothing of one person's page stays in the next one's, while a page
  // still its person's, or whose studio does not answer, keeps what was typed in
  // it. Tried with a password typed and not sent, then the same person, no
  // answer, and another person signed in from another tab. Risk: a new
  // integrator sending what an administrator had typed, or an edit lost for a
  // studio away for a moment.
  it("keeps nothing of one person's page for another", async () => {
    let answer = () => json({ user: person("Mario"), setupRequired: false });
    serve({ "GET /api/access": () => answer() });
    const looked = async () => {
      await act(async () => {
        window.dispatchEvent(new Event("focus"));
        await new Promise((resolve) => setTimeout(resolve, 20));
      });
    };
    show(<App />);
    await screen.findByRole("button", { name: /Mario/ });
    const typed = () => [...document.querySelectorAll<HTMLInputElement>("input[type=password]")].map((input) => input.value).join("");
    fireEvent.change(document.querySelector("input[type=password]")!, { target: { value: "typed" } });

    await looked();
    expect(typed()).toBe("typed");
    answer = () => {
      throw new TypeError("Failed to fetch");
    };
    await looked();
    expect(typed()).toBe("typed");

    answer = () => json({ user: person("Anna"), setupRequired: false });
    await looked();
    screen.getByRole("button", { name: /Anna/ });
    expect(typed()).toBe("");
  });
});
