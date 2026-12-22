import { act, renderHook, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { json, serve } from "./testing";
import { useStationRead } from "./useStationRead";

const fileOf = (version: string) => ({ id: "press-4", offline: JSON.stringify({ name: version }), version, errors: [], warnings: [], online: null });

const changedMeanwhile = { errors: [{ path: "$", code: "config.edit.changedMeanwhile", message: "Changed." }] };

// The studio holding one file, as versions of it: what a read answers is
// what somebody saved last, and a save made from another one is refused.
function studio(first: string) {
  const held = { version: first };
  const save = (from: string, next: string) => () => {
    if (held.version !== from) {
      return json(changedMeanwhile, 409);
    }
    held.version = next;
    return json({ version: next, errors: [] });
  };
  const fetch = serve({
    "GET /api/stations/press-4": () => json(fileOf(held.version)),
    "GET /api/stations/press-4/compare": () => json({ differences: [] }),
    "PUT /api/stations/press-4?version=v1": save("v1", "v2"),
    "PUT /api/stations/press-4?version=v2": save("v2", "v3"),
    "PUT /api/stations/press-4?version=theirs": save("theirs", "ours"),
  });
  const reads = () => fetch.mock.calls.filter(([path]) => path === "/api/stations/press-4").length;
  return { held, reads };
}

const opened = (editing: boolean) =>
  renderHook(({ revision, editing }) => useStationRead("press-4", true, revision, editing, () => {}), { initialProps: { revision: "1", editing } });

describe("useStationRead", () => {
  // Rule: while an editor is open, a file somebody else saved is not taken in
  // its place, and the editor's save is made from the file it was opened on,
  // so the studio refuses it; once the editor closes the file is read again
  // and can be changed. Risk: the other person's version slipped under a
  // draft made from the older one, whose save would then pass and undo their
  // work, or a station nobody can save until the page is reloaded.
  it("keeps the file an editor was opened on, and reads it again once it closes", async () => {
    const { held, reads } = studio("v1");
    const { result, rerender } = opened(true);
    await waitFor(() => expect(result.current.detail?.version).toBe("v1"));

    held.version = "theirs";
    rerender({ revision: "2", editing: true });
    await waitFor(() => expect(reads()).toBe(2));
    const refused = await act(() => result.current.save({}));

    expect(refused.ok).toBe(false);
    expect(held.version).toBe("theirs");
    expect(result.current.detail?.version).toBe("v1");

    rerender({ revision: "2", editing: false });
    await waitFor(() => expect(result.current.detail?.version).toBe("theirs"));
    expect((await act(() => result.current.save({}))).ok).toBe(true);
  });

  // Rule: one save after another from the same editor both go in, each made
  // from what the one before left. Risk: a person refused by their own save.
  it("saves again from what its own save left", async () => {
    const { held } = studio("v1");
    const { result } = opened(true);
    await waitFor(() => expect(result.current.detail?.version).toBe("v1"));

    expect((await act(() => result.current.save({}))).ok).toBe(true);
    expect((await act(() => result.current.save({}))).ok).toBe(true);

    expect(held.version).toBe("v3");
    await waitFor(() => expect(result.current.detail?.version).toBe("v3"));
  });
});
