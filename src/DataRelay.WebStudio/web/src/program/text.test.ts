import { describe, expect, it } from "vitest";
import { sample } from "./sample";
import type { Program } from "./model";
import { programText, readProgramText } from "./text";
import { test } from "@fast-check/vitest";
import * as fc from "fast-check";

describe("the editor's text", () => {
  // The editor's text, read back, gives exactly the program it was written
  // from, with no error. Risk: opening a transaction and saving it untouched
  // silently changing it.
  it("reads back as the program it was written from", () => {
    expect(readProgramText(programText(sample))).toEqual({ program: sample, error: null });
  });

  // The server writes every absent field as null; the program just saved has
  // to read as unchanged, or Save never goes quiet.
  it("reads a program the server wrote with nulls as the same program", () => {
    const fromServer = JSON.parse(JSON.stringify(sample, (_, value: unknown) => value)) as Record<string, unknown>;
    fromServer.end = { ...(fromServer.end as object), done: { address: '"Done"', type: "Bool", maxLength: null } };
    const same = { ...sample, end: { ...sample.end, done: { address: '"Done"', type: "Bool" } } };

    expect(programText(fromServer)).toBe(programText(same));
  });

  // Text that is not valid JSON, or is JSON but not an object (a list, a
  // number), is reported as an error and no program is produced. Risk:
  // half-typed text turning into an empty program that can be saved.
  it("gives no program for text that is not JSON, or not a transaction", () => {
    expect(readProgramText('{ "name": "x", ').error).not.toBeNull();
    expect(readProgramText("[1, 2]").error).toBe("not-an-object");
    expect(readProgramText("42").error).toBe("not-an-object");
  });
});

// Whatever built a program - the text typed, the file - and in whatever
// order its keys came, the text is the same, and reading it back and
// writing it again changes nothing.
describe("a program's text", () => {
  const reversed = (value: unknown): unknown =>
    Array.isArray(value)
      ? value.map(reversed)
      : typeof value === "object" && value !== null
        ? Object.fromEntries(
            Object.entries(value)
              .reverse()
              .map(([key, inner]) => [key, reversed(inner)]),
          )
        : value;

  // Values JSON can hold, as a file or the text give them: infinity, for
  // one, cannot come from either.
  const program = fc.dictionary(fc.string(), fc.jsonValue());

  // The text of a program does not depend on the order of its keys, and
  // reading it back and writing it again gives the same text, for any JSON
  // object. Risk: a saved program that never reads as unchanged, or text
  // laid out differently each time it opens.
  test.prop([program], { numRuns: 300 })("does not depend on key order, and survives being read back", (value) => {
    const text = programText(value);

    expect(programText(reversed(value) as Program)).toBe(text);
    const read = readProgramText(text);
    expect(read.error).toBeNull();
    expect(programText(read.program!)).toBe(text);
  });
});
