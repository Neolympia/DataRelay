import type { Key } from "../i18n/en";
import type { Condition, Step } from "./model";
import type { Problem } from "../transactions";
import { tagOf, within } from "../transactions";

// A transaction's program as a list, top to bottom as it runs: one line for
// the start, one for the local variables, one per step, one for the end.
export type Place = "start" | "variables" | `step:${number}` | "end";

// What validation found, set under the line of the program it is about.
// What has no line - the transaction's name, the list of steps as a whole -
// stays apart, so nothing found is hidden by the list. A placed finding
// keeps its whole path: the line shows it from linePath on.
export function findingsByPlace(items: Problem[], transaction: string): { placed: Map<Place, Problem[]>; apart: Problem[] } {
  const placed = new Map<Place, Problem[]>();
  const apart: Problem[] = [];
  for (const item of items) {
    const found = placeOf(item.path, transaction);
    if (found === null) {
      apart.push(item);
    } else {
      placed.set(found, [...(placed.get(found) ?? []), item]);
    }
  }
  return { placed, apart };
}

function placeOf(path: string, transaction: string): Place | null {
  for (const place of ["start", "variables", "end"] as const) {
    if (within(path, linePath(place, transaction))) {
      return place;
    }
  }
  const step = /^\[(\d+)\]/.exec(path.startsWith(`${transaction}.Steps[`) ? path.slice(`${transaction}.Steps`.length) : "");
  return step === null ? null : `step:${Number(step[1])}`;
}

// Where a line of the program sits in the station file.
export function linePath(place: Place, transaction: string): string {
  switch (place) {
    case "start":
      return `${transaction}.Start`;
    case "variables":
      return `${transaction}.Variables`;
    case "end":
      return `${transaction}.End`;
    default:
      return `${transaction}.Steps[${place.slice("step:".length)}]`;
  }
}

// A step in one line. READ and WRITE are the same step in the file with one
// tag or many; the list names them READ ALL and WRITE ALL when they move
// more than one, as the design draws them.
export type StepSummary =
  | { kind: "read" | "readAll"; name: string | null; tags: number; first: string | null }
  | { kind: "write" | "writeAll"; name: string | null; tags: number; first: string | null; packet: string | null }
  | { kind: "execute"; procedure: string | null; inputs: number; outputs: number }
  | { kind: "set"; variable: string | null; from: string | null; value: string | null }
  | { kind: "unknown" };

// The word each block of the list is shown with: the steps by their kind,
// and the three lines that are not steps.
export const blockTexts: Record<StepSummary["kind"] | "start" | "variables" | "end", Key> = {
  start: "prog.block.start",
  variables: "prog.block.variables",
  read: "prog.block.read",
  readAll: "prog.block.readAll",
  execute: "prog.block.execute",
  set: "prog.block.set",
  write: "prog.block.write",
  writeAll: "prog.block.writeAll",
  end: "prog.block.end",
  unknown: "prog.block.unknown",
};

// The four tags of a transaction's answer, and the word each is shown with.
export const answers = ["done", "error", "errorCode", "errorMessage"] as const;

export const answerTexts: Record<(typeof answers)[number], Key> = {
  done: "prog.list.done",
  error: "prog.list.error",
  errorCode: "prog.list.errorCode",
  errorMessage: "prog.list.errorMessage",
};

export function stepSummary(step: Step | null | undefined): StepSummary {
  if (step && "read" in step && step.read) {
    const tags = step.read.tags ?? [];
    return { kind: tags.length > 1 ? "readAll" : "read", name: text(step.read.name), tags: tags.length, first: text(tags[0]?.as) ?? tagOf(tags[0]?.address) };
  }
  if (step && "write" in step && step.write) {
    const tags = step.write.tags ?? [];
    return {
      kind: tags.length > 1 ? "writeAll" : "write",
      name: text(step.write.name),
      tags: tags.length,
      first: tagOf(tags[0]?.address),
      packet: text(step.write.fromPacket),
    };
  }
  if (step && "execute" in step && step.execute) {
    return {
      kind: "execute",
      procedure: text(step.execute.procedureName),
      inputs: step.execute.inputs?.length ?? 0,
      outputs: step.execute.outputs?.length ?? 0,
    };
  }
  if (step && "set" in step && step.set) {
    return { kind: "set", variable: text(step.set.variable), from: text(step.set.from), value: step.set.value ?? null };
  }
  return { kind: "unknown" };
}

// The words a condition is written with, given by the page in its language.
export type ConditionWords = {
  and: string;
  or: string;
  not: string;
  // A comparison or an event on a tag, without the tag: "= 1", "rising edge".
  leaf: (is: string | null, value: string | null) => string;
};

// A start condition written out in full, the tags as the station writes them: an
// inner combination of several conditions, and whatever NOT negates, is put
// in brackets, so it reads without an order of precedence to remember. Null
// when there is none.
export function conditionText(condition: Condition | null | undefined, words: ConditionWords): string | null {
  if (condition === null || condition === undefined) {
    return null;
  }
  return written(condition, words, false);
}

function written(condition: Condition, words: ConditionWords, inner: boolean): string {
  if ("all" in condition || "any" in condition) {
    const parts = ("all" in condition ? condition.all : condition.any) ?? [];
    const joined = parts.map((part) => written(part, words, true)).join(` ${"all" in condition ? words.and : words.or} `);
    return parts.length === 0 ? "?" : inner && parts.length > 1 ? `(${joined})` : joined;
  }
  if ("not" in condition) {
    return `${words.not} (${condition.not ? written(condition.not, words, false) : "?"})`;
  }
  if ("compare" in condition && condition.compare) {
    const { tag, is, value } = condition.compare;
    return `${tagOf(tag?.address) ?? "?"} ${words.leaf(is ?? null, value ?? null)}`;
  }
  if ("event" in condition && condition.event) {
    const { tag, is } = condition.event;
    return `${tagOf(tag?.address) ?? "?"} ${words.leaf(is ?? null, null)}`;
  }
  return "?";
}

function text(value: string | null | undefined): string | null {
  return value === undefined || value === null || value.trim() === "" ? null : value.trim();
}
