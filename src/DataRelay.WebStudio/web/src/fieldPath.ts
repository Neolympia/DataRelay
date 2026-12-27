import { useMemo } from "react";
import { sectionLabels, useCatalog } from "./catalog";
import { useI18n, type Translate } from "./i18n";
import type { Key } from "./i18n/en";
import { pieceText } from "./pieceLabel";
import { blockTexts, stepSummary } from "./program/outline";
import type { Step } from "./program/model";
import { usePieces } from "./program/pieces";

// Every field of the station file under the words its form shows, so a
// finding names the field the reader sees. A field whose name says
// different things in different places is told apart by the one around it.
// The sections of the pieces and their fields are named by the catalog.
const fieldLabels = {
  Name: "prog.form.name",
  Controller: "stations.controller",
  Plc: "settings.plc",
  Database: "settings.database",
  Credential: "settings.credential",
  Timeouts: "settings.timeouts",
  ReadMs: "settings.readMs",
  ExecuteMs: "settings.executeMs",
  WriteMs: "settings.writeMs",
  MaxConcurrentExecutions: "settings.concurrency",
  Transactions: "tx.title",
  Start: "prog.block.start",
  Variables: "prog.block.variables",
  Steps: "field.Steps",
  End: "prog.block.end",
  Overclock: "field.Overclock",
  Initial: "prog.form.initial",
  Done: "prog.list.done",
  Error: "prog.list.error",
  ErrorCode: "prog.list.errorCode",
  ErrorMessage: "prog.list.errorMessage",
  Reset: "prog.end.resets",
  Read: "prog.block.read",
  Execute: "prog.block.execute",
  Set: "prog.block.set",
  Write: "prog.block.write",
  Tags: "prog.form.tags",
  Tag: "field.Tag",
  As: "prog.form.as",
  Address: "prog.form.address",
  Type: "prog.form.plcType",
  MaxLength: "prog.form.maxLength",
  Elements: "prog.form.elements",
  TimeoutMs: "prog.form.timeout",
  ProcedureName: "prog.form.procedure",
  Inputs: "prog.form.inputs",
  Outputs: "prog.form.outputs",
  Parameter: "prog.form.parameter",
  From: "prog.form.source",
  FromPacket: "prog.form.fromPacket",
  To: "prog.form.target",
  ToPacket: "field.ToPacket",
  Variable: "prog.form.variable",
  Value: "prog.form.value",
  All: "prog.cond.kind.all",
  Any: "prog.cond.kind.any",
  Not: "prog.cond.kind.not",
  Compare: "prog.cond.kind.compare",
  Event: "prog.cond.kind.event",
  Is: "prog.cond.compareIs",
} satisfies Record<string, Key>;

const withinParent: Record<string, Key> = {
  "Event.Is": "prog.cond.eventIs",
  "Tags.Start": "prog.form.start",
};

// One item of each list of the station file: by its name when it has one,
// else by its place counted from 1, as the reader counts.
const itemLabels = {
  Transactions: "field.item.Transactions",
  Variables: "field.item.Variables",
  Steps: "field.item.Steps",
  Reset: "field.item.Reset",
  Tags: "field.item.Tags",
  Inputs: "field.item.Inputs",
  Outputs: "field.item.Outputs",
  All: "field.item.All",
  Any: "field.item.Any",
} satisfies Record<string, Key>;

const kinds = new Set(["Read", "Execute", "Set", "Write"]);

// A procedure's parameter has its type in the words of the station's
// database provider.
const parameterTypes = new Set(["Inputs.Type", "Outputs.Type"]);

// What the station's pieces name: the label of each section and of each of
// its fields by its path (sectionLabels), and the label the station's
// provider gives a parameter's type, null when it is not known.
export type FieldPieces = { sections: Record<string, string>; parameterType: string | null };

export const noFieldPieces: FieldPieces = { sections: {}, parameterType: null };

// Where the path is read from: the part of the station file at Path, so
// names and kinds of steps come from what the reader is looking at.
export type FieldBase = { path: string; node: unknown };

// One item of a list, by its place counted from 0 or by its name.
type Item = number | string;

type Token = { name: string; item: Item | null; end: number };

// An item named in a path, as the server's GivenName.Quoted writes it: between
// quotes, with the name's own quotes and backslashes marked, so a name never
// reads as a place or a path.
export function namedItem(name: string): string {
  return `["${name.replace(/[\\"]/g, "\\$&")}"]`;
}

// A path the way configuration errors and the comparison write it
// (Transactions[0].Steps[2].Execute.Inputs[0].Type, Transactions["Load"].Name)
// in the reader's words: "Step 3 · EXECUTE › Input 1 › Type". What lies
// within the prefix the reader is already in is left out. A path it cannot
// read is shown as written, so no finding loses its field.
export function describeField(t: Translate, path: string, base: FieldBase, within = base.path, pieces = noFieldPieces): string {
  if (path === "$") {
    return t("field.whole");
  }
  const tokens = tokensOf(path);
  if (tokens === null) {
    return path;
  }

  const parts: string[] = [];
  const based = path.startsWith(base.path);
  let node: unknown = base.path === "" ? base.node : undefined;
  let parent = "";
  for (let at = 0; at < tokens.length; at++) {
    const token = tokens[at];
    if (based && token.end <= base.path.length) {
      node = token.end === base.path.length ? base.node : undefined;
    } else {
      node = member(node, token.name);
      node = token.item === null ? node : itemOf(node, token.item);
    }
    let text: string;
    const prefix = path.slice(0, token.end);
    const section = token.item === null && Object.hasOwn(pieces.sections, prefix) ? pieces.sections[prefix] : undefined;
    if (section !== undefined) {
      text = pieceText(t, section);
    } else if (token.item === null && parameterTypes.has(`${parent}.${token.name}`)) {
      text = pieces.parameterType === null ? t("prog.form.parameterType") : pieceText(t, pieces.parameterType);
    } else if (token.item === null) {
      const key = labelIn(withinParent, `${parent}.${token.name}`) ?? labelIn(fieldLabels, token.name);
      text = key === undefined ? token.name : t(key);
    } else {
      const key = labelIn(itemLabels, token.name);
      const item = typeof token.item === "number" ? (nameOf(node) ?? String(token.item + 1)) : token.item;
      text = key === undefined ? `${token.name} ${item}` : t(key, { item });
      if (token.name === "Steps") {
        const kind = blockOf(node as Step | undefined, tokens[at + 1]?.name);
        if (kind !== null) {
          text = `${text} · ${t(kind)}`;
        }
      }
    }
    if (token.end > within.length || !path.startsWith(within)) {
      parts.push(text);
    }
    parent = token.name;
    // The step's kind is said with it, not as a field of its own.
    if (token.name === "Steps" && token.item !== null && kinds.has(tokens[at + 1]?.name ?? "") && tokens[at + 1].item === null) {
      at++;
      parent = tokens[at].name;
      node = member(node, parent);
    }
  }
  return parts.join(" › ");
}

export function useFieldPath(base: FieldBase): (path: string, within?: string) => string {
  const { t } = useI18n();
  const pieces = useFieldPieces();
  return (path, within) => describeField(t, path, base, within, pieces);
}

// The catalog's names, with the station's provider where the editor of a
// transaction knows it.
export function useFieldPieces(): FieldPieces {
  const known = useCatalog();
  const { parameterType } = usePieces();
  return useMemo(() => ({ sections: sectionLabels(known), parameterType }), [known, parameterType]);
}

// The label written for a name, and none for a name every object answers to
// ("constructor"): a path holds names somebody else chose.
function labelIn(labels: Readonly<Record<string, Key>>, name: string): Key | undefined {
  return Object.hasOwn(labels, name) ? labels[name] : undefined;
}

// Each member with its index, if any, and where it ends in the path.
function tokensOf(path: string): Token[] | null {
  const tokens: Token[] = [];
  const pattern = /\.?([A-Za-z]+)(?:\[(?:(\d+)|"((?:[^"\\]|\\["\\])*)")\])?/y;
  while (pattern.lastIndex < path.length) {
    const start = pattern.lastIndex;
    const match = pattern.exec(path);
    if (match === null || (start > 0 && !match[0].startsWith("."))) {
      return null;
    }
    const [whole, name] = match;
    const place: string | undefined = match[2];
    const quoted: string | undefined = match[3];
    // A list and one of its items are two places a finding can be about.
    tokens.push({ name, item: null, end: start + (whole.startsWith(".") ? 1 : 0) + name.length });
    if (place !== undefined) {
      tokens.push({ name, item: Number(place), end: pattern.lastIndex });
    } else if (quoted !== undefined) {
      tokens.push({ name, item: quoted.replace(/\\(.)/g, "$1"), end: pattern.lastIndex });
    }
  }
  return tokens.length === 0 ? null : tokens.filter((token, at) => token.item !== null || tokens[at + 1]?.item === null || at === tokens.length - 1);
}

function member(node: unknown, name: string): unknown {
  if (typeof node !== "object" || node === null || Array.isArray(node)) {
    return undefined;
  }
  const key = name.charAt(0).toLowerCase() + name.slice(1);
  return Object.hasOwn(node, key) ? (node as Record<string, unknown>)[key] : undefined;
}

// The comparison names an item of a list whose items have names by its
// name, ignoring case as the comparison does.
function itemOf(list: unknown, at: Item): unknown {
  if (!Array.isArray(list)) {
    return undefined;
  }
  return typeof at === "number" ? list[at] : list.find((item) => nameOf(item)?.toLowerCase() === at.toLowerCase());
}

function nameOf(node: unknown): string | null {
  const name = member(node, "Name");
  return typeof name === "string" && name.trim() !== "" ? name : null;
}

function blockOf(step: Step | undefined, next: string | undefined): Key | null {
  const summary = stepSummary(step);
  if (summary.kind !== "unknown") {
    return blockTexts[summary.kind];
  }
  return next !== undefined && kinds.has(next) ? (labelIn(fieldLabels, next) ?? null) : null;
}
