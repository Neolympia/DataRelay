// A transaction as a stack of blocks, in the shape the station file will
// hold it (docs/block-transactions.md). Every part may be missing while a
// program is being written: the page keeps a half-built stack as it is, and
// the server says what is wrong with it.

// Elements and start make the tag an array of its type; only read and write
// tags carry them, but the page keeps them wherever a tag is held.
export type Tag = { address?: string; type?: string; maxLength?: number | null; elements?: number | null; start?: number | null };

export type Comparison = "Equal" | "NotEqual" | "Greater" | "Less" | "GreaterOrEqual" | "LessOrEqual";

export type EventKind = "RisingEdge" | "FallingEdge" | "Changed";

// Exactly one member is set: a combination, or a leaf that watches a tag.
export type Condition =
  | { all: Condition[] }
  | { any: Condition[] }
  | { not: Condition }
  | { compare: { tag?: Tag; is?: Comparison; value?: string } }
  | { event: { tag?: Tag; is?: EventKind } };

export type ReadTag = Tag & { as?: string };

// A value handed to a procedure or a tag: a datum by name, or a fixed value.
export type Source = { from?: string; value?: string };

// A procedure input may also take a whole packet - a named read - as one
// JSON object; an output holding a JSON object may become a packet.
export type ProcedureInput = { parameter?: string; type?: string; fromPacket?: string } & Source;

export type ProcedureOutput = { parameter?: string; type?: string; to?: string; toPacket?: string };

export type WriteTag = Tag & Source;

export type Step =
  | { read: { name?: string; tags?: ReadTag[]; timeoutMs?: number } }
  | { execute: { procedureName?: string; inputs?: ProcedureInput[]; outputs?: ProcedureOutput[]; timeoutMs?: number } }
  | { set: { variable?: string } & Source }
  | { write: { name?: string; tags?: WriteTag[]; timeoutMs?: number; fromPacket?: string } };

export type Variable = { name?: string; type?: string; maxLength?: number | null; initial?: string };

export type Reset = Tag & { value?: string };

export type End = { done?: Tag; error?: Tag; errorCode?: Tag; errorMessage?: Tag; reset?: Reset[] };

export type Program = {
  name?: string;
  start?: Condition;
  // Milliseconds between two reads of the start condition; absent when it
  // is subscribed to. Kept as written, for the server to refuse a value
  // outside the allowed intervals.
  overclock?: number;
  variables?: Variable[];
  steps?: Step[];
  end?: End;
};
