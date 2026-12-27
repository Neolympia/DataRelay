import type { StationSnapshot, TransactionSnapshot } from "./engine";
import { namedItem } from "./fieldPath";
import type { Condition, Program } from "./program/model";
import type { Difference } from "./stations";

// A transaction as the station file writes it: the program the editor
// works on.
type TransactionFile = Program;

// A station file as it is written, as far as the station page reads it. The
// file is permissive: a draft may lack any part, so every part may be absent.
export type StationFile = {
  name?: string;
  controller?: string;
  plc?: PlcLinkFile;
  database?: DatabaseLinkFile;
  timeouts?: Timeouts;
  maxConcurrentExecutions?: number;
  transactions?: TransactionFile[];
};

// How the station reaches its PLC: one section per protocol, the one
// present being the protocol, which alone knows its fields.
type PlcLinkFile = Record<string, SectionFile>;

export type SectionFile = Record<string, unknown>;

// Where the station's procedures run: the name of the credential that
// connects to it, and one section per provider, the one present being the
// provider.
type DatabaseLinkFile = { credential?: string; [section: string]: unknown };

// The station's default budget per kind of block, in milliseconds.
export type Timeouts = { readMs?: number; executeMs?: number; writeMs?: number };

// Code is the key the page translates; message the same in English.
export type Problem = { path: string; code: string; message: string; values?: Record<string, string | number> };

// One transaction on the station page. Key addresses it in the page's
// address: its name, or its place in the file for one not yet named.
// Defined is false when nothing says how the transaction is set up - only
// that it runs - so the page shows no start rather than a missing one.
export type TransactionCard = {
  key: string;
  name: string;
  named: boolean;
  defined: boolean;
  start: StartSummary;
  // How often the start condition is read, in milliseconds, as the file
  // writes it; null when it is subscribed to.
  overclock: number | null;
  procedures: string[];
  steps: number;
  live: TransactionSnapshot | null;
  problems: number;
  differs: boolean;
  // What of it differs between what runs and the file, as the comparison
  // lists it; empty for one that runs but is no longer in the file.
  differences: Difference[];

  // Taken out of the file but still running, until the station is applied.
  onlineOnly: boolean;
};

export function parseStation(text: string | null): StationFile | null {
  if (text === null) {
    return null;
  }
  try {
    // A null says no more than a missing key, and a file written by hand may
    // hold one where the page tells blocks apart by which key is present. In
    // a list it keeps its place, as something with nothing in it: the server
    // names what is wrong in the others by theirs.
    const parsed: unknown = JSON.parse(text, (_, value: unknown) =>
      Array.isArray(value) ? Array.from(value, (item: unknown) => item ?? {}) : value === null ? undefined : value,
    );
    return typeof parsed === "object" && parsed !== null ? parsed : null;
  } catch {
    return null;
  }
}

// The file says what the station is meant to do; what runs says how it is
// going, and the text it was applied from how what runs is set up. Problems
// name a transaction by its place in the file, differences by its name, so
// each is matched the way it is written.
export function transactionCards(
  file: StationFile | null,
  live: StationSnapshot | null,
  problems: Problem[],
  differences: Difference[],
  applied: StationFile | null = null,
): TransactionCard[] {
  const running = live?.transactions ?? [];
  const cards: TransactionCard[] = [];

  (file?.transactions ?? []).forEach((transaction, index) => {
    const name = transaction.name?.trim() ? transaction.name.trim() : null;
    const byIndex = `Transactions[${index}]`;
    const byName = name === null ? null : `Transactions${namedItem(name)}`;
    const own = differences.filter((difference) => within(difference.path, byIndex) || (byName !== null && within(difference.path, byName)));
    cards.push({
      key: name ?? `#${index + 1}`,
      name: name ?? `#${index + 1}`,
      named: name !== null,
      ...definition(transaction),
      live: running.find((candidate) => candidate.name === name) ?? null,
      problems: problems.filter((problem) => within(problem.path, byIndex)).length,
      differs: own.length > 0,
      differences: own,
      onlineOnly: false,
    });
  });

  // Without a file - a single-file configuration, or nobody allowed to read
  // it - what runs is all there is to show; with one, what runs and is no
  // longer in it is shown too, since it runs until the station is applied.
  const inFile = new Set(cards.map((card) => card.name));
  for (const transaction of running.filter((candidate) => !inFile.has(candidate.name))) {
    const setUp = applied?.transactions?.find((candidate) => candidate.name?.trim() === transaction.name);
    cards.push({
      key: transaction.name,
      name: transaction.name,
      named: true,
      ...(setUp
        ? definition(setUp)
        : { defined: false, start: noStart, overclock: transaction.overclockMs, procedures: namesOf(transaction.procedureName), steps: 0 }),
      live: transaction,
      problems: 0,
      differs: file !== null,
      differences: [],
      onlineOnly: file !== null,
    });
  }

  return cards;
}

// A start that watches a single tag reads as that tag and its condition; one
// that combines several, or turns one round, is only counted, the blocks show the rest.
type StartSummary = { tag: string | null; kind: string | null; value: string | null; conditions: number };

const noStart: StartSummary = { tag: null, kind: null, value: null, conditions: 0 };

function definition(transaction: TransactionFile) {
  const steps = transaction.steps ?? [];
  return {
    defined: true,
    start: summarise(transaction.start),
    overclock: transaction.overclock ?? null,
    procedures: steps.flatMap((step) => ("execute" in step ? [step.execute?.procedureName?.trim() ?? ""] : [])).filter((name) => name !== ""),
    steps: steps.length,
  };
}

function summarise(start: Condition | undefined): StartSummary {
  if (start === undefined || start === null) {
    return noStart;
  }
  if ("compare" in start && start.compare) {
    return watched(start.compare.tag?.address, start.compare.is, start.compare.value ?? null);
  }
  if ("event" in start && start.event) {
    return watched(start.event.tag?.address, start.event.is, null);
  }
  return { ...noStart, conditions: leaves(start) };
}

// A condition with neither a tag nor a kind yet is none.
function watched(address: string | undefined, is: string | undefined, value: string | null): StartSummary {
  const tag = tagOf(address);
  const kind = is ?? null;
  return { tag, kind, value, conditions: tag === null && kind === null ? 0 : 1 };
}

function leaves(condition: Condition | undefined): number {
  if (condition === undefined || condition === null) {
    return 0;
  }
  if ("all" in condition) {
    return (condition.all ?? []).reduce((sum, inner) => sum + leaves(inner), 0);
  }
  if ("any" in condition) {
    return (condition.any ?? []).reduce((sum, inner) => sum + leaves(inner), 0);
  }
  if ("not" in condition) {
    return leaves(condition.not);
  }
  return 1;
}

// What runs names its procedures joined, the way the engine reports them.
function namesOf(joined: string | null | undefined): string[] {
  return (joined ?? "")
    .split(",")
    .map((name) => name.trim())
    .filter((name) => name !== "");
}

export function within(path: string, prefix: string): boolean {
  return path === prefix || path.startsWith(`${prefix}.`) || path.startsWith(`${prefix}[`);
}

// A tag's address as the file holds it, or null when it holds none.
export function tagOf(written: string | undefined): string | null {
  const address = written?.trim();
  return address ? address : null;
}

// Why a name typed for a new transaction cannot be used, or null. Compared
// as the server compares transaction names (FieldRules.ReportDuplicates):
// ignoring case, and trimmed, as the page keys a card.
export function newNameProblem(file: StationFile | null, typed: string): "required" | "taken" | null {
  const name = typed.trim();
  if (name === "") {
    return "required";
  }
  const taken = (file?.transactions ?? []).some((transaction) => transaction.name?.trim().toUpperCase() === name.toUpperCase());
  return taken ? "taken" : null;
}

// A new transaction goes last, as the parts the list of steps fills in: no
// start, since a condition holds exactly one member and the list already
// says one is missing, no steps and an answer with no tags.
export function withTransaction(file: StationFile, name: string): StationFile {
  return { ...file, transactions: [...(file.transactions ?? []), { name: name.trim(), steps: [], end: {} }] };
}

export function withoutTransaction(file: StationFile, place: number): StationFile {
  return { ...file, transactions: (file.transactions ?? []).filter((_, index) => index !== place) };
}
