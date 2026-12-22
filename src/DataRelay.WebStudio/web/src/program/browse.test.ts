import { describe, expect, it } from "vitest";
import { noPieces, type StationPieces } from "./pieces";
import type { ReadTag } from "./model";
import type { Outcome } from "../access";
import {
  appendedTo,
  type Browsed,
  childOf,
  leavesOf,
  lengthUnknown,
  maxTags,
  roomFor,
  type PlcChildren,
  type PlcNode,
  readRow,
  tagOf,
  withLeaves,
  withLength,
  writeRow,
} from "./browse";

const node = (name: string, address: string, kind: PlcNode["kind"], type: string | null, more: Partial<PlcNode> = {}): PlcNode => ({
  name,
  address,
  kind,
  typeName: type ?? name,
  type,
  maxLength: null,
  elements: null,
  expandable: kind !== "Value",
  ...more,
});

const db = (name: string): Browsed => ({ station: "press", node: node(name, name.toLowerCase(), "Container", null), name });

// A PLC as a map from a node's id to its children; any other id is refused.
function plc(tree: Record<string, PlcChildren>, asked: string[] = []) {
  return (station: string, address: string | null): Promise<Outcome<PlcChildren>> => {
    asked.push(`${station} ${address}`);
    const children = tree[address ?? ""];
    return Promise.resolve(
      children
        ? { ok: true, data: children }
        : { ok: false, status: 404, code: "browse.nodeUnknown", message: "The PLC has no such node.", values: {}, errors: [] },
    );
  };
}

describe("naming a browsed node", () => {
  // Rule: a node's name starts from the top of its tree, members follow a dot and
  // array elements go in brackets, at any depth. Tried with a member, an
  // element of an array of Int, and a member of an element of an array of
  // structures.
  // Risk: two variables of different blocks or elements read under the same
  // name, or a name the person cannot trace back to the PLC's.
  it("writes the path from the top of the tree down", () => {
    const types = db("Types");
    const ints = childOf(types, node("Ints", "ints", "Array", null, { elements: 3 }));
    const lines = childOf(types, node("Lines", "lines", "Array", null, { elements: 2 }));
    const line = childOf(lines, node("1", "lines1", "Structure", null));

    expect(childOf(types, node("Speed", "speed", "Value", "Real")).name).toBe("Types.Speed");
    expect(childOf(ints, node("0", "ints0", "Value", "Int")).name).toBe("Types.Ints[0]");
    expect(childOf(line, node("Speed", "speed1", "Value", "Real")).name).toBe("Types.Lines[1].Speed");
  });
});

describe("the rows a node becomes", () => {
  // Rule: a read row takes the node's full name, its id, type, length and
  // elements; a written row takes the id, type and length with an unnamed
  // datum; a node with no known length leaves the length out, and a node
  // dropped on a tag leaves none of the tag's elements or start. Tried with a
  // STRING[20] inside a structure, a STRING of the first level, an array of
  // 3 String[8], and an Int dropped on a tag of 4 elements from the 2nd.
  // Risk: a row that keeps a length the PLC never declared, a part of an
  // earlier array read from a new node, or a written tag linked to a datum
  // the person never chose.
  it("fill the tag from the node and nothing else", () => {
    const types = db("Types");
    const label = childOf(types, node("Label", "label", "Value", "String", { maxLength: 20 }));
    const text = childOf(types, node("Text", "text", "Value", "String"));
    const lines = childOf(types, node("Lines", "lines", "Array", "String", { maxLength: 8, elements: 3 }));
    const count = node("Count", "count", "Value", "Int");

    expect(readRow(label)).toEqual({ as: "Types.Label", address: "label", type: "String", maxLength: 20 });
    expect(writeRow(text)).toEqual({ address: "text", type: "String", maxLength: undefined, from: "" });
    expect(readRow(lines)).toEqual({ as: "Types.Lines", address: "lines", type: "String", maxLength: 8, elements: 3 });
    expect({ address: "old", type: "Int", elements: 4, start: 1, ...tagOf(count) }).toEqual({ address: "count", type: "Int" });
  });
});

describe("gathering the leaves of a node", () => {
  // Rule: a node with a type is its own leaf, without asking the PLC; one
  // without opens level by level and gives every leaf below it in the PLC's
  // order. Tried with a leaf, and a data block holding a value, a structure
  // with a nested structure, and an array of Int.
  // Risk: a "+" on a structure that inserts its leaves out of order or
  // misses those of a nested level.
  it("opens every level in order", async () => {
    const asked: string[] = [];
    const read = plc(
      {
        types: { truncated: false, nodes: [node("A", "a", "Value", "Bool"), node("S", "s", "Structure", null), node("I", "i", "Array", null)] },
        s: { truncated: false, nodes: [node("Inner", "inner", "Structure", null), node("B", "b", "Value", "Int")] },
        inner: { truncated: false, nodes: [node("C", "c", "Value", "Real")] },
        i: { truncated: false, nodes: [node("0", "i0", "Value", "Int"), node("1", "i1", "Value", "Int")] },
      },
      asked,
    );
    const types = db("Types");

    const gathered = await leavesOf(types, read);
    const leaf = await leavesOf(childOf(types, node("A", "a", "Value", "Bool")), read);

    expect(gathered).toEqual(expect.objectContaining({ unknown: 0, cut: false }));
    expect("leaves" in gathered && gathered.leaves.map((each) => each.name)).toEqual(["Types.A", "Types.S.Inner.C", "Types.S.B", "Types.I[0]", "Types.I[1]"]);
    expect("leaves" in leaf && leaf.leaves.map((each) => each.name)).toEqual(["Types.A"]);
    expect(asked).toEqual(["press types", "press s", "press inner", "press i"]);
  });

  // Rule: an array with a type is taken whole, as one tag of its type and
  // its number of elements, never as its elements; a leaf of a type DataRelay
  // cannot pass is left out and counted. Tried with arrays of 4 Byte and of
  // 3 Int, which the PLC is never asked to open, and a leaf of no type.
  // Risk: an array split into thousands of rows, or a variable of an
  // unknown type inserted where the server refuses it.
  it("takes an array with a type whole and counts what it cannot pass", async () => {
    const read = plc({
      types: {
        truncated: false,
        nodes: [
          node("Bytes", "bytes", "Array", "Byte", { elements: 4 }),
          node("Ints", "ints", "Array", "Int", { elements: 3 }),
          node("When", "when", "Value", null),
        ],
      },
    });

    const gathered = await leavesOf(db("Types"), read);

    expect("leaves" in gathered && gathered.leaves.map((each) => each.node.address)).toEqual(["bytes", "ints"]);
    expect(gathered).toEqual(expect.objectContaining({ unknown: 1, cut: false }));
  });

  // Rule: where arrays are not taken whole, an array with a type opens into
  // its elements like any other; a value keeps being its own leaf. Tried with
  // an array of 2 Int beside a Bool. Risk: an array dropped on a start
  // condition, the answer or its resets, which take single values, and the
  // whole station refused at saving.
  it("opens an array with a type where arrays are not taken whole", async () => {
    const read = plc({
      types: { truncated: false, nodes: [node("Ints", "ints", "Array", "Int", { elements: 2 }), node("A", "a", "Value", "Bool")] },
      ints: { truncated: false, nodes: [node("0", "ints0", "Value", "Int"), node("1", "ints1", "Value", "Int")] },
    });

    const gathered = await leavesOf(db("Types"), read, { arrays: false });

    expect("leaves" in gathered && gathered.leaves.map((each) => each.name)).toEqual(["Types.Ints[0]", "Types.Ints[1]", "Types.A"]);
  });

  // Rule: no more leaves than the limit are taken, and the cut is said; so is
  // a level the PLC listed only in part. Tried with a limit of 2 over three
  // leaves, and with a truncated level below the limit.
  // Risk: one "+" on a large data block that fills a block past what a
  // transaction may hold, or that silently takes only part of a node.
  it("stops at the limit and says what it left out", async () => {
    const three = { truncated: false, nodes: [node("A", "a", "Value", "Int"), node("B", "b", "Value", "Int"), node("C", "c", "Value", "Int")] };
    const types = db("Types");

    const limited = await leavesOf(types, plc({ types: three }), { limit: 2 });
    const truncated = await leavesOf(types, plc({ types: { ...three, truncated: true } }));

    expect("leaves" in limited && limited.leaves.length).toBe(2);
    expect(limited).toEqual(expect.objectContaining({ cut: true }));
    expect("leaves" in truncated && truncated.leaves.length).toBe(3);
    expect(truncated).toEqual(expect.objectContaining({ cut: true }));
  });

  // Rule: a refusal on any level is the whole answer, with no leaves. Tried
  // with a structure the PLC does not know, below a leaf already gathered.
  // Risk: a block that takes half a structure without the person knowing.
  it("gives the refusal and no leaves when a level is refused", async () => {
    const read = plc({ types: { truncated: false, nodes: [node("A", "a", "Value", "Int"), node("Gone", "gone", "Structure", null)] } });

    const gathered = await leavesOf(db("Types"), read);

    expect(gathered).toEqual(expect.objectContaining({ ok: false, code: "browse.nodeUnknown" }));
  });
});

describe("appending leaves to a table", () => {
  // Rule: leaves go at the end in their order; a node the table already holds
  // (its id trimmed) or that comes twice is skipped and counted. Tried with a
  // table holding one of three leaves, written with spaces, and a leaf given
  // twice.
  // Risk: the same tag read twice in a run, or rows the person wrote moved.
  it("adds each node once, after the rows already there", () => {
    const types = db("Types");
    const a = childOf(types, node("A", "a", "Value", "Int"));
    const b = childOf(types, node("B", "b", "Value", "Int"));
    const c = childOf(types, node("C", "c", "Value", "Int"));

    const appended = withLeaves([{ as: "Mine", address: " b " }], [a, b, c, a], readRow);

    expect(appended.rows.map((row) => row.as)).toEqual(["Mine", "Types.A", "Types.C"]);
    expect(appended).toEqual(expect.objectContaining({ added: 2, present: 2, cut: false }));
  });

  // Rule: a table takes at most as many new rows as there is room for, and
  // says that some were left out; a node it already holds takes no room and
  // is counted as present, even with no room left. Tried with room for one
  // of two new leaves beside one already held, and with no room.
  // Risk: a drop or a "+" that takes the transaction past the server's
  // limit, or a node already there reported as cut instead of present.
  it("adds no more new rows than there is room for", () => {
    const types = db("Types");
    const a = childOf(types, node("A", "a", "Value", "Int"));
    const b = childOf(types, node("B", "b", "Value", "Int"));
    const c = childOf(types, node("C", "c", "Value", "Int"));
    const held: ReadTag[] = [{ as: "Mine", address: "a" }];

    expect(withLeaves(held, [a, b, c], readRow, 1)).toEqual(expect.objectContaining({ added: 1, present: 1, cut: true }));
    expect(withLeaves(held, [a], readRow, 0)).toEqual(expect.objectContaining({ added: 0, present: 1, cut: false }));
    expect(withLeaves(held, [a, b], readRow, 0).rows).toEqual(held);
  });
});

describe("appending leaves to a block", () => {
  // Rule: a READ takes read rows and a WRITE written rows, after the tags it
  // has, keeping its other fields, as many as there is room for; any other
  // block takes nothing. Tried with a named READ with no tags yet, a WRITE
  // from a packet with no room, and a SET.
  // Risk: a "+" that writes rows of the wrong shape, drops the block's name
  // or packet, or changes a block that has no tags.
  it("fills READ and WRITE blocks only", () => {
    const leaf = childOf(db("Types"), node("A", "a", "Value", "Int"));

    expect(appendedTo({ read: { name: "Lot" } }, [leaf], 1)).toEqual({
      step: { read: { name: "Lot", tags: [{ as: "Types.A", address: "a", type: "Int", maxLength: undefined }] } },
      added: 1,
      present: 0,
      cut: false,
    });
    expect(appendedTo({ write: { fromPacket: "Out", tags: [] } }, [leaf], 0)).toEqual({
      step: { write: { fromPacket: "Out", tags: [] } },
      added: 0,
      present: 0,
      cut: true,
    });
    expect(appendedTo({ set: { variable: "X", value: "1" } }, [leaf], 1)).toBeNull();
  });
});

describe("a string's length found on the PLC", () => {
  // The types of a controller as the catalog gives them, two of which take
  // a length.
  const pieces: StationPieces = {
    page: null,
    types: [
      { name: "String", takesLength: true, longestText: 254 },
      { name: "WString", takesLength: true, longestText: 16382 },
      { name: "Int", takesLength: false, longestText: null },
    ],
    mostElements: 65535,
    overclockIntervals: null,
    findsLength: true,
    parameterType: null,
  };

  // Rule: only a single variable of a type the station's controller says
  // takes a length, without one, can ask the PLC for it, and only where the
  // station's protocol finds lengths; one with a length, an array of them,
  // any other type, any type when the controller's types are not known, and
  // any variable when the protocol does not find lengths, cannot. Tried with
  // String and WString without a length, a String[20], an array of 10 String
  // without a length, an Int, a String with no types known, and a String
  // over a protocol that does not find lengths.
  // Risk: probe writes sent to a variable of another type or shape, which
  // the server refuses, asked again for a length the structure declares, or
  // a button the protocol can only refuse.
  it("is asked only for a string without a length", () => {
    expect(lengthUnknown(node("A", "a", "Array", "String", { elements: 10 }), pieces)).toBe(false);
    expect(lengthUnknown(node("S", "s", "Value", "String"), pieces)).toBe(true);
    expect(lengthUnknown(node("W", "w", "Value", "WString"), pieces)).toBe(true);
    expect(lengthUnknown(node("L", "l", "Value", "String", { maxLength: 20 }), pieces)).toBe(false);
    expect(lengthUnknown(node("I", "i", "Value", "Int"), pieces)).toBe(false);
    expect(lengthUnknown(node("S", "s", "Value", "String"), noPieces)).toBe(false);
    expect(lengthUnknown(node("S", "s", "Value", "String"), { ...pieces, findsLength: false })).toBe(false);
  });

  // Rule: in a READ or WRITE block, every row of the node (its id trimmed)
  // still without a length (none or null) takes the one found, and is
  // counted; a row with a length keeps it, other rows and the block's other
  // fields stay; any other block takes nothing. Tried with a READ holding
  // the node twice without a length, once with 12 and another node, a WRITE
  // with the node written with spaces, and a SET.
  // Risk: a length the person wrote by hand overwritten, or another
  // variable's row given this one's length.
  it("fills the rows of the node that have none", () => {
    const read = {
      read: {
        name: "Lot",
        tags: [
          { as: "A", address: "s" },
          { as: "B", address: "s", maxLength: null },
          { as: "C", address: "s", maxLength: 12 },
          { as: "D", address: "t" },
        ],
      },
    };

    expect(withLength(read, "s", 30)).toEqual({
      step: {
        read: {
          name: "Lot",
          tags: [
            { as: "A", address: "s", maxLength: 30 },
            { as: "B", address: "s", maxLength: 30 },
            { as: "C", address: "s", maxLength: 12 },
            { as: "D", address: "t" },
          ],
        },
      },
      filled: 2,
    });
    expect(withLength({ write: { tags: [{ address: " s ", from: "X" }] } }, "s", 30)).toEqual({
      step: { write: { tags: [{ address: " s ", from: "X", maxLength: 30 }] } },
      filled: 1,
    });
    expect(withLength({ set: { variable: "X", value: "1" } }, "s", 30)).toBeNull();
  });
});

describe("the tags a transaction still takes", () => {
  // Rule: a transaction takes as many more tags as the server's limit less
  // those its READ and WRITE blocks name together, never fewer than none;
  // the answer's resets and other blocks do not count. Tried with two
  // blocks, a SET and resets, and with a program already over the limit.
  // Risk: a node or a file that fills one block up to the limit as if the
  // others were empty, so the program is refused only when saved.
  it("counts every READ and WRITE block, and nothing else", () => {
    const tags = (count: number) => Array.from({ length: count }, (_, index) => ({ address: `a${index}` }));

    expect(
      roomFor({
        steps: [{ read: { tags: tags(3) } }, { set: { variable: "X", value: "1" } }, { write: { tags: tags(2) } }],
        end: { reset: tags(5) },
      }),
    ).toBe(maxTags - 5);
    expect(roomFor({})).toBe(maxTags);
    expect(roomFor({ steps: [{ read: { tags: tags(maxTags + 1) } }] })).toBe(0);
  });
});
