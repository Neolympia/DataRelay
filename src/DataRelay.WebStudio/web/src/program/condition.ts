import type { Key } from "../i18n/en";
import type { Comparison, Condition, EventKind, Tag } from "./model";

// The kinds of block a start condition is built from: three that combine
// others and two that watch a tag.
export type ConditionKind = "all" | "any" | "not" | "compare" | "event";

export const conditionKindTexts: Record<ConditionKind, Key> = {
  all: "prog.cond.kind.all",
  any: "prog.cond.kind.any",
  not: "prog.cond.kind.not",
  compare: "prog.cond.kind.compare",
  event: "prog.cond.kind.event",
};

// How a start condition reads, by its operator or its event; the text has a
// gap for the value a comparison holds.
export const startTexts: Record<Comparison | EventKind, Key> = {
  Equal: "start.Equal",
  NotEqual: "start.NotEqual",
  Greater: "start.Greater",
  Less: "start.Less",
  GreaterOrEqual: "start.GreaterOrEqual",
  LessOrEqual: "start.LessOrEqual",
  RisingEdge: "start.RisingEdge",
  FallingEdge: "start.FallingEdge",
  Changed: "start.Changed",
};

// The text of a start condition's operator or event as the file names it,
// or null when it names none the page knows.
export function startKey(is: string | null | undefined): Key | null {
  return is !== null && is !== undefined && Object.hasOwn(startTexts, is) ? startTexts[is as keyof typeof startTexts] : null;
}

export function conditionKind(condition: Condition | null | undefined): ConditionKind | null {
  if (condition === null || condition === undefined) {
    return null;
  }
  return (["all", "any", "not", "compare", "event"] as const).find((kind) => kind in condition) ?? null;
}

// The conditions directly inside a block: a combination's parts, what NOT
// negates, nothing for a leaf.
function inner(condition: Condition): Condition[] {
  if ("all" in condition) {
    return condition.all ?? [];
  }
  if ("any" in condition) {
    return condition.any ?? [];
  }
  if ("not" in condition) {
    return condition.not ? [condition.not] : [];
  }
  return [];
}

// A new block of a kind. A leaf starts with the first operator or event of
// its list, as its form shows it, and no tag: the server names what is
// missing. NOT starts negating a new comparison, since it cannot be empty.
export function newCondition(kind: ConditionKind): Condition {
  switch (kind) {
    case "all":
      return { all: [] };
    case "any":
      return { any: [] };
    case "not":
      return { not: newCondition("compare") };
    case "compare":
      return { compare: { is: "Equal" } };
    case "event":
      return { event: { is: "RisingEdge" } };
  }
}

// A block turned into another kind keeps what fits: AND and OR swap keeping
// their parts; a leaf becomes the first part of the combination it is
// turned into, so "Trigger = 1" grows into "Trigger = 1 AND ..."; NOT
// keeps the first of what it receives; a comparison and an event keep
// their tag. What does not fit is lost: see lostBy.
export function withKind(condition: Condition | null | undefined, kind: ConditionKind): Condition {
  const from = conditionKind(condition);
  if (condition === null || condition === undefined || from === null) {
    return newCondition(kind);
  }
  if (from === kind) {
    return condition;
  }
  const parts = from === "compare" || from === "event" ? [condition] : inner(condition);
  switch (kind) {
    case "all":
      return { all: parts };
    case "any":
      return { any: parts };
    case "not":
      return { not: parts[0] ?? newCondition("compare") };
    case "compare":
      return { compare: { ...leaf(condition), is: "Equal" } };
    case "event":
      return { event: { ...leaf(condition), is: "RisingEdge" } };
  }
}

// A leaf's tag, the part a comparison and an event share.
function leaf(condition: Condition): { tag?: Tag } {
  const tag = "compare" in condition ? condition.compare?.tag : "event" in condition ? condition.event?.tag : undefined;
  return tag === undefined ? {} : { tag };
}

// How many of the conditions directly inside a block a change of kind
// would throw away, so the page asks before losing them.
export function lostBy(condition: Condition | null | undefined, kind: ConditionKind): number {
  const from = conditionKind(condition);
  if (condition === null || condition === undefined || from === null || from === kind) {
    return 0;
  }
  const parts = inner(condition).length;
  return kind === "compare" || kind === "event" ? parts : kind === "not" ? Math.max(0, parts - 1) : 0;
}
