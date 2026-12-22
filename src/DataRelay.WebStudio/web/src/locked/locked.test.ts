import { describe, expect, it } from "vitest";
import type { Access } from "../access";
import { hasStarted, shutRefusal } from "./locked";

const locked: Access = { setupRequired: false, user: null, locked: { shutForSeconds: null, codeLocation: "x" } };

describe("hasStarted", () => {
  // Rule: the studio counts as started only when an answer came and it does
  // not carry `locked`; no answer, or the locked server's answer, is not it.
  // Risk: the page moving on while the locked server is still the one
  // answering, or never moving on, shown as a studio that is stuck starting.
  it("is true only for an answer without locked", () => {
    expect(hasStarted(null)).toBe(false);
    expect(hasStarted(locked)).toBe(false);
    expect(hasStarted({ setupRequired: false, user: null })).toBe(true);
  });
});

describe("shutRefusal", () => {
  // Rule: a form shut for some seconds when the page loads becomes the
  // refusal `unlock.shut` carrying those seconds and the moment they end;
  // a form not shut gives none. Risk: a countdown that restarts or never
  // shows for somebody who reloads the page while the form is shut.
  it("carries the seconds and when they end, and is none when not shut", () => {
    const before = Date.now();
    const refusal = shutRefusal(30);
    expect(refusal?.code).toBe("unlock.shut");
    expect(refusal?.values.seconds).toBe(30);
    expect(Number(refusal?.values.until)).toBeGreaterThanOrEqual(before + 30000);
    expect(shutRefusal(null)).toBeNull();
  });
});
