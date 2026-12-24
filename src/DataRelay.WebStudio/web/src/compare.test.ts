import { describe, expect, it } from "vitest";
import { inlineDiff, lineDiff, unifiedLines } from "./compare";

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

describe("unifiedLines", () => {
  // Rule: two values told in one column keep every line of both, those they share once, and
  // where they part what was taken out comes before what was put in its place; a side with
  // no value gives only the other's lines. Risk: a line of the evidence dropped, or an old
  // value read as the one that replaced it.
  it("puts what was taken out before what replaced it", () => {
    const told = (before: string[], after: string[]) => unifiedLines(before, after).map(({ text, side }) => `${side} ${text}`);
    expect(told(["{", "a: 1", "b: 1", "}"], ["{", "a: 2", "b: 1", "c: 1", "}"])).toEqual([
      "same {",
      "removed a: 1",
      "added a: 2",
      "same b: 1",
      "added c: 1",
      "same }",
    ]);
    expect(told([], ["a", "b"])).toEqual(["added a", "added b"]);
    expect(told(["a", "b"], [])).toEqual(["removed a", "removed b"]);
  });
});

describe("inlineDiff", () => {
  // Rule: whatever the two values, the start, what was taken out and the end make up the one
  // before, and the start, what was put in and the end the one after. Tried with values that
  // share an end, all, nothing, overlapping repeats, and characters of two code units. Risk:
  // the audit log showing a value nobody ever wrote.
  it("always gives both values back", () => {
    const values = ["", "a", "aa", "aaa", "opc.tcp://10.0.4.21:4840", "opc.tcp://10.0.4.22:4840", "700", "Line 😀", "Line 😁", "DemoDb"];
    for (const before of values) {
      for (const after of values) {
        const { start, removed, added, end } = inlineDiff(before, after);
        expect(start + removed + end).toBe(before);
        expect(start + added + end).toBe(after);
      }
    }
  });

  // Rule: what two values share is written once only where it is at least half of the longer
  // one; two different words, two numbers and a character of two code units change whole.
  // Risk: a change cut into crumbs nobody can read, such as 1500 to 1600 told as 5 to 6.
  it("tells the shared part apart only where it helps", () => {
    expect(inlineDiff("opc.tcp://10.0.4.21:4840", "opc.tcp://10.0.4.22:4840")).toEqual({ start: "opc.tcp://10.0.4.2", removed: "1", added: "2", end: ":4840" });
    expect(inlineDiff("Observer", "Integrator")).toEqual({ start: "", removed: "Observer", added: "Integrator", end: "" });
    expect(inlineDiff("1500", "1600")).toEqual({ start: "", removed: "1500", added: "1600", end: "" });
    expect(inlineDiff("Line 😀", "Line 😁")).toEqual({ start: "Line ", removed: "😀", added: "😁", end: "" });
  });
});
