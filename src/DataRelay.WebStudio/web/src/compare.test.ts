import { describe, expect, it } from "vitest";
import { indented, inlineDiff, lineDiff, unifiedLines, visible } from "./compare";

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

describe("lineDiff", () => {
  // Rule: however many lines two values have, they are compared in a moment:
  // the lines both start and end with are the same, and past what anybody
  // reads the others are all a change. Tried with a hundred thousand lines a
  // side that share the first and the last. Risk: one long saved text taking
  // down the audit page of whoever opens it.
  it("never compares every line with every other", () => {
    const lines = (word: string) => ["first", ...Array.from({ length: 100_000 }, (_, at) => `${word}${at}`), "last"];

    const { before, after } = lineDiff(lines("a"), lines("b"));

    for (const side of [before, after]) {
      expect(side).toHaveLength(100_002);
      expect(side[0]).toEqual({ text: "first", changed: false });
      expect(side[100_001]).toEqual({ text: "last", changed: false });
      expect(side.slice(1, -1).every((line) => line.changed)).toBe(true);
    }
  });
});

describe("indented", () => {
  // Rule: a character that is not seen, or that turns the reading order
  // round, is shown as its code, and every other stays as it is. Tried with a
  // space of no width, a mark that turns the order, and letters outside
  // ASCII. Risk: a second person approving a name that reads as another.
  it("shows what cannot be seen as its code", () => {
    expect(indented('{"as":"spe\\u200Bed\\u202E","from":"velocità 速度"}')).toBe('{\n  "as": "spe\\u200Bed\\u202E",\n  "from": "velocità 速度"\n}');
  });
});

describe("visible", () => {
  // Rule: a character as blank as a space without being one is shown as its
  // code, whatever kind of character it is, and what lays a text out (a space,
  // a line's end, a tab, the wide space of Chinese and Japanese) stays. Tried
  // with a no-break space, a letter that fills a place without a sign, a blank
  // braille sign, a selector of variants and an escape. Risk: a second person
  // approving a change to "Load" that is made to another transaction.
  it("shows blanks that are no space as their codes", () => {
    for (const code of [0xa0, 0x3164, 0x2800, 0xfe0f, 0x1b]) {
      expect(visible(`Load${String.fromCharCode(code)}`)).toBe(`Load\\u${code.toString(16).toUpperCase().padStart(4, "0")}`);
    }
    const laidOut = `a b\n\tc${String.fromCharCode(0x3000)}速度`;
    expect(visible(laidOut)).toBe(laidOut);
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
