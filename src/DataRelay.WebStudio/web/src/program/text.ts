import type { Program } from "./model";

// The editor's text and the program, both ways. The text is the
// transaction exactly as the station file will hold it.

// Keys come out in one fixed order whatever built the program - the text
// typed, the file the server sent - so a saved program reads as unchanged
// and its text is laid out the same every time it opens. A null says no more than a missing key, and the
// server writes one for every absent field, so nulls are left out.
const keyOrder = [
  "name",
  "as",
  "address",
  "type",
  "maxLength",
  "elements",
  "start",
  "all",
  "any",
  "not",
  "compare",
  "event",
  "tag",
  "is",
  "variables",
  "variable",
  "initial",
  "steps",
  "read",
  "execute",
  "set",
  "write",
  "procedureName",
  "parameter",
  "inputs",
  "outputs",
  "tags",
  "from",
  "fromPacket",
  "value",
  "to",
  "toPacket",
  "timeoutMs",
  "end",
  "done",
  "error",
  "errorCode",
  "errorMessage",
  "reset",
];

function rank(key: string): number {
  const index = keyOrder.indexOf(key);
  return index === -1 ? keyOrder.length : index;
}

function ordered(value: unknown): unknown {
  if (Array.isArray(value)) {
    return value.map(ordered);
  }
  if (typeof value !== "object" || value === null) {
    return value;
  }
  return Object.fromEntries(
    Object.entries(value)
      .filter(([, inner]) => inner !== undefined && inner !== null)
      .sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b))
      .map(([key, inner]) => [key, ordered(inner)]),
  );
}

export function programText(program: Program): string {
  return JSON.stringify(ordered(program), null, 2);
}

export type TextReading = { program: Program; error: null } | { program: null; error: string };

// Text that is not JSON, or JSON that is not a transaction at all, gives
// no program, so nothing can be saved until it is put right; anything shaped like a
// transaction is taken, and what is wrong inside it is the server's to say.
export function readProgramText(text: string): TextReading {
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch (error) {
    return { program: null, error: error instanceof Error ? error.message : String(error) };
  }
  if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
    return { program: null, error: "not-an-object" };
  }
  return { program: parsed, error: null };
}
