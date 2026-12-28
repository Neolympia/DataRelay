import { afterEach, describe, expect, it, vi } from "vitest";
import { read, send, signOut } from "./access";

// Every module of the page, as text, to find who calls fetch() itself.
const sources = import.meta.glob<string>(["./**/*.ts", "./**/*.tsx", "!./**/*.test.ts", "!./**/*.test.tsx"], { query: "?raw", import: "default", eager: true });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("the studio's header", () => {
  // Every call to the API, a read as much as a change, carries the studio's
  // own header, without which the server refuses it. Risk: the operator's
  // save or sign-out silently does nothing, or a page that shows nothing.
  it("marks every call as the studio's own", async () => {
    const fetch = vi.fn<typeof globalThis.fetch>(() => Promise.resolve(new Response("{}")));
    vi.stubGlobal("fetch", fetch);

    await send("/api/access/sign-out");
    await send("/api/stations", { name: "a" });
    await read("/api/stations");

    for (const call of fetch.mock.calls) {
      expect(call[1]?.headers).toMatchObject({ "X-DataRelay": "1" });
    }
    expect(fetch.mock.calls[1][1]?.headers).toMatchObject({ "Content-Type": "application/json" });
  });

  // No module of the page calls fetch() but the one that adds the header:
  // the others go through it. Risk: a new read that the server refuses,
  // found only by the person who opens that part of the page.
  it("is added by the one module that calls fetch", () => {
    const callers = Object.entries(sources)
      .filter(([, text]) => /(?<![\w.])fetch\(/.test(text))
      .map(([path]) => path);

    expect(callers).toEqual(["./access.ts"]);
  });
});

describe("the session's proof", () => {
  // The proof an answer opens a session with goes with every call after it,
  // and another given later takes its place, also when the browser refuses
  // the page its storage. Risk: a person signed in whom the server takes for
  // nobody, at once or after changing their own password.
  it.each([true, false])("goes with every call once given, storage allowed: %s", async (stored) => {
    const storage = new Map<string, string>();
    const whenAllowed = <T>(act: () => T) => {
      if (!stored) {
        throw new DOMException("refused", "SecurityError");
      }
      return act();
    };
    vi.stubGlobal("localStorage", {
      getItem: (key: string) => whenAllowed(() => storage.get(key) ?? null),
      setItem: (key: string, value: string) => whenAllowed(() => storage.set(key, value)),
    });
    let proof = "first";
    const fetch = vi.fn<typeof globalThis.fetch>((path) =>
      Promise.resolve(new Response("{}", path === "/api/stations" ? {} : { headers: { "X-DataRelay-Session": proof } })),
    );
    vi.stubGlobal("fetch", fetch);

    await send("/api/access/sign-in", {});
    await read("/api/stations");
    proof = "second";
    await send("/api/access/password", {});
    await read("/api/stations");

    expect(fetch.mock.calls[1][1]?.headers).toMatchObject({ "X-DataRelay-Session": "first" });
    expect(fetch.mock.calls[3][1]?.headers).toMatchObject({ "X-DataRelay-Session": "second" });
  });
});

describe("signing out", () => {
  // Rule: the proof goes with the session it opened, from the browser's storage
  // too, and stays when the studio could not close it. Risk: the other tabs,
  // which hear of the proof going, never told that nobody is signed in; or a
  // session still open that the page can no longer close.
  it("drops the proof once the studio has closed the session", async () => {
    const storage = new Map<string, string>();
    vi.stubGlobal("localStorage", {
      getItem: (key: string) => storage.get(key) ?? null,
      setItem: (key: string, value: string) => storage.set(key, value),
      removeItem: (key: string) => storage.delete(key),
    });
    let status = 500;
    vi.stubGlobal("fetch", (path: string) =>
      Promise.resolve(new Response("{}", path === "/api/access/sign-in" ? { headers: { "X-DataRelay-Session": "mine" } } : { status })),
    );
    await send("/api/access/sign-in", {});

    await signOut();
    expect(storage.get("datarelay.session")).toBe("mine");
    status = 200;
    await signOut();
    expect(storage.size).toBe(0);
  });
});

describe("send", () => {
  // A refusal's JSON body is returned as its status, code, message and
  // values, so the page can translate it in the reader's language. Risk: the
  // operator sees a raw English server message instead of a translated one.
  it("reads a refusal's code and values", async () => {
    vi.stubGlobal("fetch", () =>
      Promise.resolve(new Response(JSON.stringify({ code: "access.passwordTooShort", message: "short", values: { min: 12 } }), { status: 400 })),
    );

    const outcome = await send("/api/access/setup", {});

    expect(outcome).toMatchObject({ ok: false, status: 400, code: "access.passwordTooShort", values: { min: 12 } });
  });

  // The countdown is measured from when the answer arrived, however long the
  // page then stays open. Risk: a countdown counted from each redraw, so a lock
  // that has ended still shows as shut, or a wait starts again at every render.
  it("turns a wait in seconds into the moment it ends", async () => {
    vi.stubGlobal("fetch", () =>
      Promise.resolve(new Response(JSON.stringify({ code: "access.lockedOut", message: "wait", values: { seconds: 60 } }), { status: 429 })),
    );
    const before = Date.now();

    const outcome = await send("/api/access/sign-in", {});

    expect(outcome.ok).toBe(false);
    const until = outcome.ok ? 0 : Number(outcome.values.until);
    expect(until).toBeGreaterThanOrEqual(before + 60_000);
    expect(until).toBeLessThanOrEqual(Date.now() + 60_000);
  });

  // A refusal that lists errors, as a station change refused for its file,
  // keeps every error with its field; any other refusal has none. Risk: the
  // operator told a station cannot be applied without being told why.
  it("keeps the errors a refusal lists", async () => {
    const errors = [
      { path: "Name", code: "", message: "missing" },
      { path: "Transactions[0]", code: "", message: "wrong" },
    ];
    vi.stubGlobal("fetch", () => Promise.resolve(new Response(JSON.stringify({ errors, warnings: [] }), { status: 422 })));

    expect(await send("/api/stations/a/apply", { reason: "r" })).toMatchObject({ ok: false, status: 422, code: null, errors });

    vi.stubGlobal("fetch", () => Promise.resolve(new Response(JSON.stringify({ code: "access.denied", message: "no" }), { status: 403 })));
    expect(await send("/api/stations/a/apply", { reason: "r" })).toMatchObject({ errors: [] });
  });

  // A refusal whose body is not JSON, such as a proxy's error page, comes
  // back with its text as the message and no code. Risk: a parse error thrown
  // into the page instead of something the operator can read.
  it("keeps a refusal that is not JSON as its text", async () => {
    vi.stubGlobal("fetch", () => Promise.resolve(new Response("Bad gateway", { status: 502 })));

    expect(await send("/api/state")).toMatchObject({ ok: false, code: null, message: "Bad gateway" });
  });

  // While the service restarts nothing answers at all. That has to come
  // back as a refusal like any other, or a form waiting on it stays busy
  // for good with nothing said.
  it("turns a server that cannot be reached into a refusal", async () => {
    vi.stubGlobal("fetch", () => Promise.reject(new TypeError("Failed to fetch")));

    expect(await send("/api/access/sign-in", {})).toMatchObject({ ok: false, status: 0, code: "network.unreachable" });
  });
});

describe("read", () => {
  // A successful read returns the studio's JSON answer as it came. Risk: a
  // page showing nothing, or something reshaped, for data the server sent.
  it("gives what the studio answered", async () => {
    vi.stubGlobal("fetch", () => Promise.resolve(new Response(JSON.stringify({ a: 1 }))));

    expect(await read("/api/stations")).toEqual({ a: 1 });
  });

  // Nothing waiting on a read may be left hanging: a refusal and no answer
  // at all both come back as nothing, never as an error.
  it("gives nothing when refused or when nothing answers", async () => {
    vi.stubGlobal("fetch", () => Promise.resolve(new Response("", { status: 403 })));
    expect(await read("/api/stations")).toBeNull();

    vi.stubGlobal("fetch", () => Promise.reject(new TypeError("Failed to fetch")));
    expect(await read("/api/stations")).toBeNull();
  });
});
