import { describe, expect, it } from "vitest";
import { lostBy, newCondition, withKind } from "./condition";
import type { Condition } from "./model";

const trigger = { address: "Linea/Trigger", type: "Int" };
const ready = { address: "Linea/Pronto", type: "Bool" };
const compare: Condition = { compare: { tag: trigger, is: "Greater", value: "1" } };
const event: Condition = { event: { tag: ready, is: "FallingEdge" } };
const all: Condition = { all: [compare, event, { not: compare }] };

describe("a start condition's block changed to another kind", () => {
  // Rule: AND and OR turn into each other keeping every part, in order; a
  // block turned into its own kind stays the very same. Tried with an AND
  // of three, both ways, and with AND to AND. Risk: a change of AND to OR
  // that empties a condition built block by block.
  it("swaps AND and OR keeping the parts", () => {
    const any = withKind(all, "any");

    expect(any).toEqual({ any: [compare, event, { not: compare }] });
    expect(withKind(any, "all")).toEqual(all);
    expect(withKind(all, "all")).toBe(all);
  });

  // Rule: a leaf turned into AND, OR or NOT becomes the first block inside
  // it, and what NOT negated becomes the first part of an AND or an OR.
  // Tried with a comparison into each of the three, an event into AND, and
  // a NOT into OR. Risk: a comparison typed in full lost when the
  // integrator only meant to add a second one beside it.
  it("puts a leaf inside the combination it becomes", () => {
    expect(withKind(compare, "all")).toEqual({ all: [compare] });
    expect(withKind(compare, "any")).toEqual({ any: [compare] });
    expect(withKind(compare, "not")).toEqual({ not: compare });
    expect(withKind(event, "all")).toEqual({ all: [event] });
    expect(withKind({ not: compare }, "any")).toEqual({ any: [compare] });
  });

  // Rule: NOT keeps the first part of the AND or OR it replaces, and an
  // empty one becomes NOT of a new comparison, never an empty NOT. Tried
  // with an AND of three and an empty OR. Risk: a NOT with nothing to
  // negate, which the file cannot hold as a condition.
  it("keeps the first part under NOT", () => {
    expect(withKind(all, "not")).toEqual({ not: compare });
    expect(withKind({ any: [] }, "not")).toEqual({ not: { compare: { is: "Equal" } } });
    expect(newCondition("not")).toEqual({ not: { compare: { is: "Equal" } } });
  });

  // Rule: a comparison and an event turn into each other keeping the tag,
  // with the first operator or event of the list; anything else becomes a
  // new leaf with no tag. Tried with a comparison into an event and back,
  // an AND into a comparison, and a missing or unknown block into each
  // kind. Risk: a node id typed by hand lost by choosing "event", or a
  // kind changed on a block the file wrote in a way the page does not know.
  it("keeps a leaf's tag across leaves", () => {
    expect(withKind(compare, "event")).toEqual({ event: { tag: trigger, is: "RisingEdge" } });
    expect(withKind(event, "compare")).toEqual({ compare: { tag: ready, is: "Equal" } });
    expect(withKind(all, "compare")).toEqual({ compare: { is: "Equal" } });
    for (const kind of ["all", "any", "not", "compare", "event"] as const) {
      expect(withKind(undefined, kind)).toEqual(newCondition(kind));
      expect(withKind({} as Condition, kind)).toEqual(newCondition(kind));
    }
  });

  // Rule: a change of kind counts the blocks directly inside that it would
  // throw away: all of them to a leaf, all but the first to NOT, none
  // between AND and OR, from a leaf, or to the same kind. Tried with an
  // AND of three into each kind, a NOT into an event, a comparison into
  // AND, and nothing. Risk: blocks lost with no question asked, or a
  // question asked where nothing is lost.
  it("counts the blocks a change would lose", () => {
    expect((["all", "any", "not", "compare", "event"] as const).map((kind) => lostBy(all, kind))).toEqual([0, 0, 2, 3, 3]);
    expect(lostBy({ not: compare }, "event")).toBe(1);
    expect(lostBy(compare, "all")).toBe(0);
    expect(lostBy(undefined, "compare")).toBe(0);
  });
});
