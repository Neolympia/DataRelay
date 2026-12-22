import { describe, expect, it } from "vitest";
import { type Browsed, maxTags, roomFor } from "./browse";
import type { Program } from "./model";
import { panelTarget } from "./panelTarget";

const leaf = (address: string): Browsed => ({
  station: "press",
  name: address,
  node: { name: address, address, kind: "Value", typeName: "Int", type: "Int", maxLength: null, elements: null, expandable: false },
});

describe("the block the PLC panel appends to", () => {
  // Rule: the panel's "+" appends to the READ or WRITE opened last, and
  // never takes the transaction past the server's limit of tags over all
  // its blocks: what does not fit is left out and said. Tried with a WRITE
  // one tag short of the limit, given two, beside a READ holding the rest.
  // Risk: a "+" on a large node that fills its block as if the others were
  // empty, so the program is refused only when saved.
  it("takes no more tags than the transaction has room for", () => {
    const program: Program = {
      steps: [{ read: { tags: Array.from({ length: maxTags - 1 }, (_, index) => ({ address: `r${index}` })) } }, { write: { name: "Out", tags: [] } }],
    };
    let changed = program;

    const target = panelTarget(
      program,
      roomFor(program),
      new Set([0, 1]),
      (next) => (changed = next),
      (key) => key,
    );

    expect(target?.label).toBe("prog.block.write Out");
    expect(target?.receive([leaf("a"), leaf("b")])).toEqual({ added: 1, present: 0, cut: true });
    expect(roomFor(changed)).toBe(0);
  });
});
