import type { Outcome, Refused } from "../access";
import type { Key } from "../i18n/en";
import type { Program, ReadTag, Reset, Step, Tag, WriteTag } from "./model";
import { type StationPieces, takesLength } from "./pieces";

// A station's PLC as the server lists it: whether DataRelay reaches its
// endpoint, the saved file gives no usable PLC to reach, or the protocol the
// file names cannot browse it.
export type PlcState = "Reachable" | "Unreachable" | "NoLink" | "NotBrowsable";

export const plcStateTexts: Record<PlcState, Key> = {
  Reachable: "plc.state.Reachable",
  Unreachable: "plc.state.Unreachable",
  NoLink: "plc.state.NoLink",
  NotBrowsable: "plc.state.NotBrowsable",
};

export type PlcEntry = { id: string; name: string | null; endpoint: string | null; state: PlcState };

type PlcNodeKind = "Container" | "Structure" | "Array" | "Value";

// One node of a PLC's tree. Type is the type a transaction gives it, or null
// when DataRelay cannot read or write it; TypeName is what the PLC calls it
// either way. An array of a type DataRelay knows is both: it opens into its
// elements and has their type, with their number.
export type PlcNode = {
  name: string;
  address: string;
  kind: PlcNodeKind;
  typeName: string;
  type: string | null;
  maxLength: number | null;
  elements: number | null;
  expandable: boolean;
};

export type PlcChildren = { truncated: boolean; nodes: PlcNode[] };

export type ReadChildren = (station: string, address: string | null) => Promise<Outcome<PlcChildren>>;

// A node as the panel holds it: the station whose PLC has it, and its name
// from the top of the PLC's tree down, members after a dot.
export type Browsed = { station: string; node: PlcNode; name: string };

// What a row needs of a node, wherever the node was found: browsed on the PLC
// or read from a file of the controller's tool.
export type Leaf = { name: string; node: Pick<PlcNode, "address" | "type" | "maxLength"> & { elements?: number | null } };

// As many tags as a transaction may name in its READ and WRITE blocks
// together (ProgramParser.MaxTags on the server).
export const maxTags = 4096;

// How many more tags the transaction takes: a node or a file put into one of
// its blocks takes no more, so what is left out is said when it is added
// rather than refused when the program is saved.
export function roomFor(program: Program): number {
  const named = (program.steps ?? []).reduce(
    (count, step) => count + ("read" in step ? (step.read?.tags?.length ?? 0) : 0) + ("write" in step ? (step.write?.tags?.length ?? 0) : 0),
    0,
  );
  return Math.max(0, maxTags - named);
}

// Members follow a dot, array elements go in brackets: Types.Recipe.Speed,
// Types.Ints[0], Types.Lines[2].Speed.
export function childOf(parent: Browsed, node: PlcNode): Browsed {
  const name = parent.node.kind === "Array" ? `${parent.name}[${node.name}]` : `${parent.name}.${node.name}`;
  return { station: parent.station, node, name };
}

// The tag a node fills: an array is read from its first element. A STRING
// outside a structure comes without a length, since the PLC does not say it,
// and the server asks for one; a length or start left from an earlier node
// never stays.
export function tagOf(node: Leaf["node"]): Tag {
  return {
    address: node.address,
    type: node.type ?? undefined,
    maxLength: node.maxLength ?? undefined,
    elements: node.elements ?? undefined,
    start: undefined,
  };
}

export const readRow = (leaf: Leaf): ReadTag => ({ as: leaf.name, ...tagOf(leaf.node) });

// A written tag starts with an unnamed datum, as a new row does: what it
// takes is the person's to choose, or the link by name's.
export const writeRow = (leaf: Leaf): WriteTag => ({ ...tagOf(leaf.node), from: "" });

export const resetRow = (leaf: Browsed): Reset => ({ ...tagOf(leaf.node) });

export type Gathered = {
  leaves: Browsed[];
  // Leaves of a type DataRelay cannot read or write, left out.
  unknown: number;
  // Whether some leaves were left out: the limit was reached, or the PLC
  // listed only part of a node.
  cut: boolean;
};

// How a place takes a node's leaves: at most `limit` of them, and arrays
// whole only where `arrays` says so, since a READ or WRITE reads an array as
// one tag but a start condition, the answer and its resets take single
// values.
export type Gather = { limit?: number; arrays?: boolean };

// What a node puts into a block: itself when it has a type, otherwise every
// leaf below it, in the order the PLC lists them, opening one level at a time.
// A refusal on any level gives nothing, so a block never takes half a
// structure without saying why.
export async function leavesOf(item: Browsed, read: ReadChildren, { limit = maxTags, arrays = true }: Gather = {}): Promise<Gathered | Refused> {
  const gathered: Gathered = { leaves: [], unknown: 0, cut: false };
  const visit = async (at: Browsed): Promise<Refused | null> => {
    if (at.node.type !== null && (arrays || at.node.kind !== "Array")) {
      if (gathered.leaves.length >= limit) {
        gathered.cut = true;
      } else {
        gathered.leaves.push(at);
      }
      return null;
    }
    if (!at.node.expandable) {
      gathered.unknown++;
      return null;
    }
    const answer = await read(at.station, at.node.address);
    if (!answer.ok) {
      return answer;
    }
    gathered.cut ||= answer.data.truncated;
    for (const node of answer.data.nodes) {
      if (gathered.leaves.length >= limit) {
        gathered.cut = true;
        return null;
      }
      const refused = await visit(childOf(at, node));
      if (refused) {
        return refused;
      }
    }
    return null;
  };
  return (await visit(item)) ?? gathered;
}

// What went into a table: how many rows were added, how many it already
// held, and whether some were left out for lack of room.
export type Added = { added: number; present: number; cut: boolean };

export type Appended<T> = Added & { rows: T[] };

// Leaves become rows at the end of a table, in their order, at most `room`
// of them. A node the table already holds, or that comes twice, is not added
// again, and takes no room: the same tag read twice in a run is a mistake,
// never an intent.
export function withLeaves<T extends Tag, L extends Leaf>(rows: T[], leaves: L[], row: (leaf: L) => T, room = Infinity): Appended<T> {
  const held = new Set(rows.map((each) => each.address?.trim() ?? "").filter((id) => id !== ""));
  const added: T[] = [];
  let present = 0;
  let cut = false;
  for (const leaf of leaves) {
    if (held.has(leaf.node.address)) {
      present++;
    } else if (added.length >= room) {
      cut = true;
    } else {
      held.add(leaf.node.address);
      added.push(row(leaf));
    }
  }
  return { rows: [...rows, ...added], added: added.length, present, cut };
}

// A READ or WRITE block with the leaves appended to its tags, as many as the
// transaction has room for; null for a block that has no tags to take them.
export function appendedTo(step: Step, leaves: Browsed[], room: number): (Added & { step: Step }) | null {
  if ("read" in step && step.read) {
    const { rows, ...added } = withLeaves(step.read.tags ?? [], leaves, readRow, room);
    return { step: { read: { ...step.read, tags: rows } }, ...added };
  }
  if ("write" in step && step.write) {
    const { rows, ...added } = withLeaves(step.write.tags ?? [], leaves, writeRow, room);
    return { step: { write: { ...step.write, tags: rows } }, ...added };
  }
  return null;
}

// A single variable of a type that takes a length, whose length the PLC
// does not say: the server can find it by writes the PLC refuses, where the
// station's protocol offers it. It probes no array, whose length is typed
// by hand.
export const lengthUnknown = (node: PlcNode, pieces: StationPieces): boolean =>
  pieces.findsLength && node.kind !== "Array" && takesLength(pieces, node.type ?? undefined) && node.maxLength === null;

// A READ or WRITE block whose rows of the node, still without a length, take
// the one found; rows given a length by hand keep it. Null for a block that
// has no tags.
export function withLength(step: Step, address: string, maxLength: number): { step: Step; filled: number } | null {
  let filled = 0;
  const fill = <T extends Tag>(rows: T[]): T[] =>
    rows.map((row) => {
      if (row.address?.trim() !== address || (row.maxLength !== undefined && row.maxLength !== null)) {
        return row;
      }
      filled++;
      return { ...row, maxLength };
    });
  if ("read" in step && step.read) {
    const tags = fill(step.read.tags ?? []);
    return { step: { read: { ...step.read, tags } }, filled };
  }
  if ("write" in step && step.write) {
    const tags = fill(step.write.tags ?? []);
    return { step: { write: { ...step.write, tags } }, filled };
  }
  return null;
}
