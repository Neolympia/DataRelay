import type { Key } from "../i18n/en";
import { wholeNumber } from "../wholeNumber";
import type { End, Program, Source, Step } from "./model";

// The changes a form makes to a program. Each returns a new program and
// leaves the one it was given as it was, so React sees the change and the
// saved program stays what it was.

export function withStep(program: Program, index: number, step: Step): Program {
  const steps = [...(program.steps ?? [])];
  steps[index] = step;
  return { ...program, steps };
}

export function withRow<T>(rows: T[] | null | undefined, index: number, row: T): T[] {
  const next = [...(rows ?? [])];
  next[index] = row;
  return next;
}

export function withoutRow<T>(rows: T[] | null | undefined, index: number): T[] {
  return (rows ?? []).filter((_, at) => at !== index);
}

// An emptied field leaves the file, as if never written: the server then
// names what is missing, instead of a value that is an empty name.
export function textField(text: string): string | undefined {
  return text === "" ? undefined : text;
}

// A number field that is not a whole number the file can hold leaves the
// file too, so a half-typed "-" never becomes a zero, nor "1e3" a thousand.
export function numberField(text: string): number | undefined {
  return wholeNumber(text) ?? undefined;
}

// Where a value handed on comes from: a datum by name, a fixed value, or -
// for a procedure's input or a whole write - a packet. A source written by
// hand with more than one is shown as the first; the server refuses it.
export type SourceKind = "from" | "value" | "fromPacket";

export function sourceKind(source: Source & { fromPacket?: string }): SourceKind {
  return source.from !== undefined && source.from !== null
    ? "from"
    : source.value !== undefined && source.value !== null
      ? "value"
      : source.fromPacket !== undefined && source.fromPacket !== null
        ? "fromPacket"
        : "from";
}

// Sets one kind of source and drops the others. The text is kept even when
// empty, so the kind chosen stays chosen: an empty fixed value is a value
// (an empty string for the PLC), an empty name the server refuses.
export function withSource<T extends Source & { fromPacket?: string }>(row: T, kind: SourceKind, text: string): T {
  return { ...without(row, ["from", "value", "fromPacket"]), [kind]: text } as T;
}

// Where a procedure's output goes: a datum by name, or a packet.
export type TargetKind = "to" | "toPacket";

// The word each kind of source or target is shown with.
export const kindTexts: Record<SourceKind | TargetKind, Key> = {
  from: "prog.form.kind.from",
  value: "prog.form.kind.value",
  fromPacket: "prog.form.kind.fromPacket",
  to: "prog.form.kind.to",
  toPacket: "prog.form.kind.toPacket",
};

export function targetKind(output: { to?: string; toPacket?: string }): TargetKind {
  return (output.to === undefined || output.to === null) && output.toPacket !== undefined && output.toPacket !== null ? "toPacket" : "to";
}

export function withTarget<T extends { to?: string; toPacket?: string }>(row: T, kind: TargetKind, text: string): T {
  return { ...without(row, ["to", "toPacket"]), [kind]: text } as T;
}

function without(row: object, keys: string[]): object {
  return Object.fromEntries(Object.entries(row).filter(([key]) => !keys.includes(key)));
}

// The kinds of step a list can add, each added empty: the server names
// what it still needs.
export type StepKind = "read" | "execute" | "set" | "write";

export function withNewStep(program: Program, kind: StepKind): Program {
  return { ...program, steps: [...(program.steps ?? []), { [kind]: {} } as Step] };
}

export function withoutStep(program: Program, index: number): Program {
  return { ...program, steps: withoutRow(program.steps, index) };
}

// A step swaps place with its neighbour; past either end nothing moves.
export function withMovedStep(program: Program, index: number, by: -1 | 1): Program {
  const steps = [...(program.steps ?? [])];
  const other = index + by;
  if (index < 0 || other < 0 || other >= steps.length) {
    return program;
  }
  [steps[index], steps[other]] = [steps[other], steps[index]];
  return { ...program, steps };
}

// The steps a list holds open are known by their place, as the steps
// themselves: when a step leaves or moves, its open line goes with it.
export function openWithout(open: ReadonlySet<number>, index: number): Set<number> {
  return new Set([...open].filter((at) => at !== index).map((at) => (at > index ? at - 1 : at)));
}

export function openMoved(open: ReadonlySet<number>, index: number, by: -1 | 1): Set<number> {
  const other = index + by;
  return new Set([...open].map((at) => (at === index ? other : at === other ? index : at)));
}

// The answer as its form leaves it. An answer tag whose fields are all
// emptied leaves the answer, and an emptied list of resets leaves it too; an
// answer left with nothing leaves the file (a member left undefined is not
// written), so the server warns that the PLC will not be answered rather
// than accepting an empty answer. A reset row just added and still empty
// stays, to be filled.
export function withEnd(program: Program, end: End): Program {
  const kept = Object.fromEntries(
    Object.entries(end).filter(([key, part]) =>
      key === "reset"
        ? Array.isArray(part) && part.length > 0
        : part !== undefined && part !== null && Object.values(part as object).some((field) => field !== undefined),
    ),
  );
  return { ...program, end: Object.keys(kept).length === 0 ? undefined : kept };
}

// Whether a row hands on or takes something. An empty fixed value is still
// a value - an empty string for the procedure or the PLC - while an empty
// name is a row nobody filled in.
export function sourceLinked(input: Source & { fromPacket?: string }): boolean {
  return filled(input.from) || (input.value !== undefined && input.value !== null) || filled(input.fromPacket);
}

export function targetLinked(output: { to?: string; toPacket?: string }): boolean {
  return filled(output.to) || filled(output.toPacket);
}

function filled(text: string | undefined | null): boolean {
  return text !== undefined && text !== null && text !== "";
}
