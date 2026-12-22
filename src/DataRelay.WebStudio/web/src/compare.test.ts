import { describe, expect, it } from "vitest";
import { lineDiff } from "./compare";

describe("lineDiff", () => {
  // Rule: of two values set side by side, a line both have, in the order both
  // have it, is the same, and every other line on either side is a change.
  // Risk: a changed key hidden among the lines that did not change, or a line
  // that did not change marked as one that did.
  it("marks only the lines that differ", () => {
    const shown = lineDiff(["{", '  "name": "Scarti",', '  "steps": [],', "}"], ["{", '  "name": "Scarti",', '  "steps": [1],', '  "end": {}', "}"]);
    expect(shown.before.map((line) => line.changed)).toEqual([false, false, true, false]);
    expect(shown.after.map((line) => line.changed)).toEqual([false, false, true, true, false]);
  });
});
