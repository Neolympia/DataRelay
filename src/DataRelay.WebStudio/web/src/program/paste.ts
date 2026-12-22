// Cells copied from a spreadsheet, pasted into a table of the editor as a
// spreadsheet would take them: from the cell holding the cursor, to the
// right and downwards.

import { numberField, sourceKind, targetKind, textField, withSource, withTarget } from "./edit";
import type { Source, Tag } from "./model";

// How one column of a table takes a pasted text.
export type ColumnPaste<T> = (row: T, text: string) => T;

// The cells a table pastes itself: more than one. A single cell, or none,
// is left to the browser, which puts it into the field where the cursor
// stands, as anywhere else.
export function cellsToPaste(text: string): string[][] | null {
  const lines = cellsOf(text);
  return lines.length > 1 || (lines.length === 1 && lines[0].length > 1) ? lines : null;
}

// The text a spreadsheet puts on the clipboard: cells split by tabs, lines
// by line breaks, and one line break after the last line. A cell holding a
// line break, a tab or a quote comes between quotes, its own quotes doubled.
// A cell that only starts with a quote, such as "DB_Out"."Lot", is not
// quoted (nothing closes it before a tab or a line break) and is kept as
// it is.
function cellsOf(text: string): string[][] {
  const lines: string[][] = [];
  let line: string[] = [];
  let at = 0;
  while (at < text.length) {
    const quoted = text[at] === '"' ? quotedCell(text, at) : null;
    let cell: string;
    if (quoted) {
      cell = quoted.cell;
      at = quoted.end;
    } else {
      let end = at;
      while (end < text.length && !"\t\r\n".includes(text[end])) {
        end++;
      }
      cell = text.slice(at, end);
      at = end;
    }
    line.push(cell);
    if (text[at] === "\t") {
      at++;
      continue;
    }
    at += text.startsWith("\r\n", at) ? 2 : at < text.length ? 1 : 0;
    lines.push(line);
    line = [];
  }
  // A tab closing the text leaves its line open, ending in an empty cell.
  if (line.length > 0) {
    lines.push([...line, ""]);
  }
  return lines;
}

function quotedCell(text: string, start: number): { cell: string; end: number } | null {
  let cell = "";
  let at = start + 1;
  while (at < text.length) {
    if (text[at] !== '"') {
      cell += text[at++];
    } else if (text[at + 1] === '"') {
      cell += '"';
      at += 2;
    } else {
      at++;
      return at === text.length || "\t\r\n".includes(text[at]) ? { cell, end: at } : null;
    }
  }
  return null;
}

// The rows once the cells are pasted from a row and a column. A line past
// the last row adds a row, started from the table's empty one; a cell past
// the last column is left out and counted, so the page can say so.
export function pasted<T>(
  rows: T[],
  empty: T,
  columns: ColumnPaste<T>[],
  cells: string[][],
  from: { row: number; column: number },
): { rows: T[]; lines: number; columnsLeftOut: number } {
  const next = [...rows];
  let columnsLeftOut = 0;
  cells.forEach((line, index) => {
    const at = from.row + index;
    next[at] = line.reduce((row, text, offset) => columns[from.column + offset]?.(row, text) ?? row, next[at] ?? empty);
    columnsLeftOut = Math.max(columnsLeftOut, from.column + line.length - columns.length);
  });
  return { rows: next, lines: cells.length, columnsLeftOut };
}

// How a tag's own cells take a pasted text, in the order of tagCells.
export function tagPaste<T extends Tag>(): ColumnPaste<T>[] {
  return [textPaste("address"), textPaste("type"), numberPaste("maxLength")];
}

// A column of free text takes the text as if typed: an empty cell empties it.
export function textPaste<T>(key: keyof T & string): ColumnPaste<T> {
  return (row, text) => ({ ...row, [key]: textField(text) });
}

// A column of a whole number takes the text as if typed: what is not a
// whole number leaves the file.
export function numberPaste<T>(key: keyof T & string): ColumnPaste<T> {
  return (row, text) => ({ ...row, [key]: numberField(text) });
}

// A pasted source or target keeps the kind its row has, as a typed one does.
export function sourcePaste<T extends Source & { fromPacket?: string }>(row: T, text: string): T {
  return withSource(row, sourceKind(row), text);
}

export function targetPaste<T extends { to?: string; toPacket?: string }>(row: T, text: string): T {
  return withTarget(row, targetKind(row), text);
}
