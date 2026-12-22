import { describe, expect, it } from "vitest";
import { test } from "@fast-check/vitest";
import * as fc from "fast-check";
import type { Condition } from "./model";
import { conditionText, findingsByPlace, stepSummary } from "./outline";
import { sample } from "./sample";

const words = {
  and: "AND",
  or: "OR",
  not: "NOT",
  leaf: (is: string | null, value: string | null) => `${is}${value === null ? "" : ` ${value}`}`,
};

const at = (path: string) => ({ path, code: "", message: path });

describe("the findings of a transaction, line by line", () => {
  // Rule: a finding goes under the line its path names in this transaction -
  // Start, Variables, End, or the step of its index - with its whole path;
  // anything else stays apart. Tried with each line, Steps[1] against
  // Steps[10], the transaction's name, the list of steps as a whole, a member
  // whose name only begins like a line's, and another transaction's step.
  // Risk: an error shown under the wrong step, or not shown at all.
  it("sets each finding under the line its path names", () => {
    const { placed, apart } = findingsByPlace(
      [
        at("Transactions[0].Start.All[1].Compare.Value"),
        at("Transactions[0].Variables[0].Type"),
        at("Transactions[0].End"),
        at("Transactions[0].Steps[1].Execute.Inputs[0].Type"),
        at("Transactions[0].Steps[10]"),
        at("Transactions[0].Name"),
        at("Transactions[0].Steps"),
        at("Transactions[0].StartDelay"),
        at("Transactions[1].Steps[1]"),
      ],
      "Transactions[0]",
    );

    expect(Object.fromEntries([...placed].map(([place, items]) => [place, items.map((item) => item.path)]))).toEqual({
      start: ["Transactions[0].Start.All[1].Compare.Value"],
      variables: ["Transactions[0].Variables[0].Type"],
      end: ["Transactions[0].End"],
      "step:1": ["Transactions[0].Steps[1].Execute.Inputs[0].Type"],
      "step:10": ["Transactions[0].Steps[10]"],
    });
    expect(apart.map((item) => item.path)).toEqual(["Transactions[0].Name", "Transactions[0].Steps", "Transactions[0].StartDelay", "Transactions[1].Steps[1]"]);
  });

  // Rule: whatever the paths, every finding is kept exactly once, under a
  // line or apart, with its message. Risk: the list hiding something the
  // server found, which the integrator then never fixes.
  test.prop([fc.array(fc.string(), { maxLength: 20 })])("keeps every finding once", (paths) => {
    const { placed, apart } = findingsByPlace(paths.map(at), "Transactions[0]");
    const kept = [...[...placed.values()].flat(), ...apart].map((item) => item.message).sort();
    expect(kept).toEqual([...paths].sort());
  });
});

describe("a step in one line", () => {
  // Rule: READ and WRITE are named READ ALL and WRITE ALL when they move more
  // than one tag, and READ and WRITE with one tag or none. Tried with 0, 1
  // and 2 tags. Risk: the list naming a step differently from the design and
  // the guide.
  it("names a read or a write by how many tags it moves", () => {
    const tags = (count: number) => Array.from({ length: count }, (_, i) => ({ address: `Db/T${i}`, as: `T${i}` }));

    expect([0, 1, 2].map((count) => stepSummary({ read: { tags: tags(count) } }).kind)).toEqual(["read", "read", "readAll"]);
    expect([0, 1, 2].map((count) => stepSummary({ write: { tags: tags(count) } }).kind)).toEqual(["write", "write", "writeAll"]);
  });

  // Rule: a step reads as what it does with the values it has: name, tag
  // count and first tag, the procedure and its parameter counts, the variable
  // and its source; blank text counts as missing. Risk: a summary that shows
  // another step's data, or a blank name as if it were one.
  it("summarises every kind of step from its own fields", () => {
    expect(sample.steps!.map(stepSummary)).toEqual([
      { kind: "readAll", name: "Dati pezzo", tags: 2, first: "OrderId" },
      { kind: "read", name: null, tags: 1, first: "Ricetta" },
      { kind: "execute", procedure: "dbo.Controlla", inputs: 2, outputs: 1 },
      { kind: "set", variable: "Esito", from: "Allowed", value: null },
      { kind: "write", name: null, tags: 1, first: "Linea/Allowed", packet: null },
      { kind: "write", name: "Esito", tags: 1, first: "Linea/Codice", packet: null },
      { kind: "execute", procedure: "dbo.Registra", inputs: 1, outputs: 1 },
      { kind: "write", name: "Dalla risposta", tags: 1, first: "Linea/Lotto", packet: "Risposta" },
    ]);
    expect(stepSummary({ read: { name: "  ", tags: [{ as: " ", address: "Db/X" }] } })).toEqual({
      kind: "read",
      name: null,
      tags: 1,
      first: "Db/X",
    });
  });

  // Rule: a step with no known member, or whose member is empty, reads as
  // unknown. Tried with an empty object, null, a member set to null and a key
  // the format does not have. Risk: a half-typed step breaking the whole
  // list while the JSON is being written.
  it("reads a step of no known kind as unknown", () => {
    const steps = [{}, null, { read: null }, { repeat: {} }] as unknown as Parameters<typeof stepSummary>[0][];
    expect(steps.map((step) => stepSummary(step).kind)).toEqual(["unknown", "unknown", "unknown", "unknown"]);
  });
});

describe("a start condition in words", () => {
  // Rule: the condition is written in full with the tags as the station writes them;
  // a combination inside another is bracketed when it holds more than one
  // condition, and what NOT negates always is. Risk: a start that reads as a
  // different logic from the one that runs.
  it("writes a combined start with its brackets", () => {
    expect(conditionText(sample.start, words)).toBe("Linea/Trigger Equal 1 AND (Linea/Pronto Equal true OR NOT (Linea/Manuale Equal true))");
  });

  // Rule: one condition reads without brackets; a combination of one reads as
  // that condition; an empty combination or a missing part reads as "?", and
  // no start at all as null. Risk: a half-written start looking complete.
  it("marks what is missing", () => {
    const leaf: Condition = { event: { tag: { address: "Db/Go" }, is: "RisingEdge" } };

    expect(conditionText(leaf, words)).toBe("Db/Go RisingEdge");
    expect(conditionText({ any: [{ all: [leaf] }] }, words)).toBe("Db/Go RisingEdge");
    expect(conditionText({ all: [] }, words)).toBe("?");
    expect(conditionText({ compare: { tag: {}, is: "Equal", value: "1" } }, words)).toBe("? Equal 1");
    expect(conditionText(undefined, words)).toBeNull();
  });
});
