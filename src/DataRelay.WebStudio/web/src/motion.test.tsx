import { renderHook, act } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { setStill, useStill } from "./motion";

describe("motion", () => {
  afterEach(() => {
    setStill(false);
    vi.unstubAllGlobals();
  });

  // The page moves until its person chooses otherwise, even on a computer that
  // asks for reduced motion: the choice is the account's alone. Risk: the
  // studio still at its first opening on every computer set to reduce motion,
  // as Windows is when its animation effects are off.
  it("moves by default, whatever the computer asks", () => {
    vi.stubGlobal("matchMedia", (query: string) => ({ matches: query.includes("reduce"), addEventListener() {}, removeEventListener() {} }));
    const { result } = renderHook(() => useStill());
    expect(result.current).toBe(false);
    expect(document.documentElement.hasAttribute("data-still")).toBe(false);
  });

  // A choice of a still page marks the root, which the styles read, and is
  // told at once to whatever reads it in the scripts; choosing motion again
  // takes both back. Risk: an animation that keeps running after the person
  // asked for none, or one that never comes back.
  it("marks the page still and tells its readers, both ways", () => {
    const { result } = renderHook(() => useStill());
    act(() => setStill(true));
    expect([result.current, document.documentElement.hasAttribute("data-still")]).toEqual([true, true]);
    act(() => setStill(false));
    expect([result.current, document.documentElement.hasAttribute("data-still")]).toEqual([false, false]);
  });
});
