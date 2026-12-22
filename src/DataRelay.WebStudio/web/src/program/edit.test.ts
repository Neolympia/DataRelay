import { describe, expect, it } from "vitest";
import {
  numberField,
  openMoved,
  openWithout,
  sourceKind,
  targetKind,
  textField,
  withEnd,
  withMovedStep,
  withNewStep,
  withoutRow,
  withoutStep,
  withRow,
  withSource,
  withStep,
  withTarget,
} from "./edit";
import { sample } from "./sample";

describe("the changes a form makes", () => {
  // Rule: a step changed by a form replaces that step and no other, in a new
  // program, and the program it came from stays as it was. Tried with the
  // third step of the sample, and with a program that has no steps yet.
  // Risk: a form that changes the saved program in place, so the page sees
  // nothing to save, or that moves a neighbour.
  it("replaces one step and leaves the program it came from", () => {
    const before = JSON.stringify(sample);
    const set = { set: { variable: "Esito", value: "true" } };

    const changed = withStep(sample, 2, set);

    expect(changed.steps?.[2]).toEqual(set);
    expect(changed.steps?.filter((_, index) => index !== 2)).toEqual(sample.steps?.filter((_, index) => index !== 2));
    expect(JSON.stringify(sample)).toBe(before);
    expect(withStep({}, 0, set).steps).toEqual([set]);
  });

  // Rule: a row is replaced or removed at its place, in a new list, and a
  // missing list counts as empty. Tried with the first, middle and last of
  // three rows, and with no list. Risk: a table that changes or removes a
  // row other than the one clicked.
  it("replaces and removes a row at its place", () => {
    const rows = ["a", "b", "c"];

    expect([0, 1, 2].map((index) => withRow(rows, index, "x"))).toEqual([
      ["x", "b", "c"],
      ["a", "x", "c"],
      ["a", "b", "x"],
    ]);
    expect([0, 1, 2].map((index) => withoutRow(rows, index))).toEqual([
      ["b", "c"],
      ["a", "c"],
      ["a", "b"],
    ]);
    expect(rows).toEqual(["a", "b", "c"]);
    expect(withRow(undefined, 0, "x")).toEqual(["x"]);
    expect(withoutRow(undefined, 0)).toEqual([]);
  });

  // Rule: an emptied text field leaves the file; anything else is kept as
  // typed, spaces included. Tried with "", " " and " a ". Risk: an empty
  // name saved as a name, or a value trimmed behind the integrator's back.
  it("leaves an emptied text field out", () => {
    expect([textField(""), textField(" "), textField(" a ")]).toEqual([undefined, " ", " a "]);
  });

  // Rule: a number field keeps whole numbers a 32-bit integer holds,
  // negative and zero included (the server judges them), and leaves out
  // whatever is not one, written with an exponent or in hexadecimal included.
  // Tried with "5000", "0", "-1", "", " ", "-", "1.5", "abc", "1e3", "0x10"
  // and "2147483648". Risk: a half-typed field saved as a zero timeout, or a
  // value the server cannot read making it refuse the whole station.
  it("keeps only whole numbers from a number field", () => {
    expect(["5000", "0", "-1"].map(numberField)).toEqual([5000, 0, -1]);
    expect(["", " ", "-", "1.5", "abc", "1e3", "0x10", "2147483648"].map(numberField)).toEqual(Array(8).fill(undefined));
  });

  // Rule: a source has one kind - a datum, a fixed value or a packet -
  // chosen ones replace the others, and its text is kept even when empty, so
  // the choice stays; a source with none reads as a datum, one with several
  // as the first of datum, value, packet. Tried by setting each kind on a
  // row holding all three, an empty fixed value, and the other fields of the
  // row. Risk: a write that hands the PLC both a datum and a fixed value, or
  // a choice that springs back as soon as the text is emptied.
  it("keeps one kind of source", () => {
    const row = { parameter: "Mode", from: "OrderId", value: "2", fromPacket: "Dati" };

    expect(withSource(row, "from", "Lotto")).toEqual({ parameter: "Mode", from: "Lotto" });
    expect(withSource(row, "value", "")).toEqual({ parameter: "Mode", value: "" });
    expect(withSource(row, "fromPacket", "Dati")).toEqual({ parameter: "Mode", fromPacket: "Dati" });
    expect(sourceKind(withSource(row, "value", ""))).toBe("value");
    expect([sourceKind({}), sourceKind(row), sourceKind({ value: "2", fromPacket: "Dati" }), sourceKind({ fromPacket: "Dati" })]).toEqual([
      "from",
      "from",
      "value",
      "fromPacket",
    ]);
  });

  // Rule: an output goes to a datum or to a packet, never both; one with
  // neither reads as a datum, one with both as the datum. Tried by setting
  // each kind on an output holding both, and an empty packet name. Risk: an
  // output stored twice.
  it("keeps one kind of target", () => {
    const row = { parameter: "Risposta", to: "Allowed", toPacket: "Risposta" };

    expect(withTarget(row, "to", "Esito")).toEqual({ parameter: "Risposta", to: "Esito" });
    expect(withTarget(row, "toPacket", "")).toEqual({ parameter: "Risposta", toPacket: "" });
    expect([targetKind({}), targetKind(row), targetKind({ toPacket: "" })]).toEqual(["to", "to", "toPacket"]);
  });
});

describe("the changes to the list of steps", () => {
  const before = JSON.stringify(sample);
  const steps = sample.steps ?? [];

  // Rule: a step is added at the end of the list, empty, of the kind
  // chosen, in a new program; a program with no steps yet gets its first.
  // Tried with each of the four kinds on the sample, and on an empty
  // program. Risk: a step added in the middle of a program, or one already
  // filled with values the integrator never wrote.
  it("adds an empty step at the end", () => {
    for (const kind of ["read", "execute", "set", "write"] as const) {
      const added = withNewStep(sample, kind);

      expect(added.steps).toEqual([...steps, { [kind]: {} }]);
    }
    expect(withNewStep({}, "set").steps).toEqual([{ set: {} }]);
    expect(JSON.stringify(sample)).toBe(before);
  });

  // Rule: a step is removed at its place and the others keep their order.
  // Tried with the first, a middle and the last of the sample's eight.
  // Risk: the step next to the one confirmed removed instead.
  it("removes a step at its place", () => {
    for (const index of [0, 3, 7]) {
      expect(withoutStep(sample, index).steps).toEqual(steps.filter((_, at) => at !== index));
    }
    expect(JSON.stringify(sample)).toBe(before);
  });

  // Rule: a step moves one place up or down by swapping with its neighbour,
  // the others staying where they are; the first does not move up nor the
  // last down. Tried with the third step both ways, the first up and the
  // last down. Risk: a step that vanishes or doubles past an end of the
  // list, or a move that shifts a third step.
  it("moves a step one place", () => {
    const up = withMovedStep(sample, 2, -1).steps;
    const down = withMovedStep(sample, 2, 1).steps;

    expect(up).toEqual([steps[0], steps[2], steps[1], ...steps.slice(3)]);
    expect(down).toEqual([steps[0], steps[1], steps[3], steps[2], ...steps.slice(4)]);
    expect(withMovedStep(sample, 0, -1)).toBe(sample);
    expect(withMovedStep(sample, 7, 1)).toBe(sample);
    expect(JSON.stringify(sample)).toBe(before);
  });

  // Rule: an open step stays open when steps around it leave or move, and
  // only it: removing a step closes it and moves each open step after it up;
  // moving a step carries its open state, and its neighbour's, with them.
  // Tried by removing a step that is open and below others open, a step
  // closed above open ones, and moving an open step next to a closed one
  // both ways. Risk: after a move, the form of another step open under the
  // integrator's eyes.
  it("keeps the open steps with their steps", () => {
    expect(openWithout(new Set([0, 1, 3]), 1)).toEqual(new Set([0, 2]));
    expect(openWithout(new Set([2, 4]), 0)).toEqual(new Set([1, 3]));
    expect(openMoved(new Set([1, 5]), 1, 1)).toEqual(new Set([2, 5]));
    expect(openMoved(new Set([1, 5]), 2, -1)).toEqual(new Set([2, 5]));
    expect(openMoved(new Set([1, 2]), 1, 1)).toEqual(new Set([1, 2]));
  });
});

describe("the answer as its form leaves it", () => {
  // Rule: an answer tag with every field emptied and an emptied list of
  // resets leave the answer; an answer left with nothing leaves the file;
  // a reset row just added stays, empty. Tried with Done emptied beside
  // Error, an empty reset list, a reset row with nothing in it, and every
  // part emptied. Risk: an empty answer saved, which the server accepts
  // silently while the PLC is never told the run ended.
  it("drops the emptied parts of the answer", () => {
    const error = { address: "Linea/Error", type: "Bool" };

    expect(withEnd({}, { done: { address: undefined, type: undefined }, error }).end).toEqual({ error });
    expect(withEnd({}, { error, reset: [] }).end).toEqual({ error });
    expect(withEnd({}, { reset: [{}] }).end).toEqual({ reset: [{}] });
    expect(JSON.stringify(withEnd(sample, { done: {}, error: { maxLength: undefined }, reset: [] }))).not.toContain('"end"');
  });
});
