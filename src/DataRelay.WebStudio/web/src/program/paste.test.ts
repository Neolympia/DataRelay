import { describe, expect, it } from "vitest";
import type { ReadTag, WriteTag } from "./model";
import { cellsToPaste, pasted, sourcePaste, tagPaste, targetPaste, textPaste } from "./paste";

describe("the cells of a spreadsheet's text", () => {
  // Rule: a tab ends a cell and a line break - CR LF, LF or CR alone -
  // ends a line; the one break after the last line adds no line. Tried with
  // two lines of two cells ending in CR LF, and with LF and CR alone.
  // Risk: an empty row added under every paste, or a sheet copied on
  // another system read as a single line.
  it("splits cells at tabs and lines at line breaks", () => {
    expect(cellsToPaste("a\tb\r\nc\td\r\n")).toEqual([
      ["a", "b"],
      ["c", "d"],
    ]);
    expect(cellsToPaste("a\nb")).toEqual([["a"], ["b"]]);
    expect(cellsToPaste("a\rb\r")).toEqual([["a"], ["b"]]);
  });

  // Rule: an empty cell stays a cell, at the start, in the middle or at the
  // end of a line - the text's last too, with no line break after it - and
  // an empty line in the middle stays a line. Tried with "a<tab><tab>b",
  // "<tab>b", "a<tab>" before a line break and at the end of the text, and
  // a blank line between two.
  // Risk: the cells after an empty one shifting into the wrong column, or
  // a last empty cell not emptying its field.
  it("keeps empty cells and empty lines", () => {
    expect(cellsToPaste("a\t\tb\r\n\tb\r\na\t\r\n")).toEqual([
      ["a", "", "b"],
      ["", "b"],
      ["a", ""],
    ]);
    expect(cellsToPaste("a\t")).toEqual([["a", ""]]);
    expect(cellsToPaste("a\r\n\r\nb")).toEqual([["a"], [""], ["b"]]);
  });

  // Rule: a single cell, with or without its line break, and an empty text
  // are left to the browser: nothing for the table to paste. Tried with
  // "Lot", "Lot" and a CR LF, and "".
  // Risk: a name pasted into the middle of a field replacing the whole
  // field, as the table pastes, instead of going where the cursor stands.
  it("leaves a single cell to the browser", () => {
    expect(cellsToPaste("Lot")).toBeNull();
    expect(cellsToPaste("Lot\r\n")).toBeNull();
    expect(cellsToPaste("")).toBeNull();
  });

  // Rule: a cell between quotes, closed before a tab, a line break or the
  // end, is read without them, keeping its line breaks and tabs, with each
  // doubled quote read as one. Tried with a line break, a tab and doubled
  // quotes inside quotes.
  // Risk: a cell holding a line break split into two rows, or its quotes
  // written into the file.
  it("reads a quoted cell whole", () => {
    expect(cellsToPaste('"x\r\ny"\t"p\tq"\t"say ""hi"""\r\n')).toEqual([["x\r\ny", "p\tq", 'say "hi"']]);
  });

  // Rule: a cell that starts with a quote but is not closed before a tab, a
  // line break or the end is kept as written, quotes included. Tried with
  // the address "DB_Out"."Lot" and with a quote never closed.
  // Risk: an address's quotes eaten, or the rest of the paste swallowed
  // into one cell.
  it("keeps a cell that only starts with a quote", () => {
    expect(cellsToPaste('"DB_Out"."Lot"\tInt\r\n"open\tb')).toEqual([
      ['"DB_Out"."Lot"', "Int"],
      ['"open', "b"],
    ]);
  });
});

describe("cells pasted into a table", () => {
  const columns = [textPaste<ReadTag>("as"), ...tagPaste<ReadTag>()];

  // Rule: the cells land from the row and the column given, to the right
  // and downwards, replacing what they cover and leaving every other cell
  // as it was; a line past the last row adds a row started from the empty
  // one. Tried with two lines of two cells pasted at row 1, column 1 of a
  // two-row table, so the second line adds a row.
  // Risk: a paste that moves to the first column, rewrites cells it does
  // not cover, or loses the lines past the end.
  it("fills from the cell given and adds the rows missing", () => {
    const rows: ReadTag[] = [
      { as: "Lot", address: "n1", type: "Int" },
      { as: "Weight", address: "n2", type: "Real" },
    ];

    const outcome = pasted<ReadTag>(
      rows,
      {},
      columns,
      [
        ["m2", "DInt"],
        ["m3", "String"],
      ],
      { row: 1, column: 1 },
    );

    expect(outcome.rows).toEqual([
      { as: "Lot", address: "n1", type: "Int" },
      { as: "Weight", address: "m2", type: "DInt" },
      { address: "m3", type: "String" },
    ]);
    expect(outcome.lines).toBe(2);
    expect(rows[1].address).toBe("n2");
  });

  // Rule: cells past the table's last column are left out, and the count
  // is the most any line had past it. Tried with lines of five and six
  // cells pasted from the first column of a four-column table.
  // Risk: extra cells written into fields that do not exist, or dropped
  // without the page saying so.
  it("counts the columns left out", () => {
    const outcome = pasted<ReadTag>(
      [],
      {},
      columns,
      [
        ["Lot", "n1", "Int", "", "x"],
        ["Weight", "n2", "Real", "", "x", "y"],
      ],
      { row: 0, column: 0 },
    );

    expect(outcome.rows).toEqual([
      { as: "Lot", address: "n1", type: "Int" },
      { as: "Weight", address: "n2", type: "Real" },
    ]);
    expect(outcome.columnsLeftOut).toBe(2);
  });

  // Rule: a pasted cell is taken as the same text typed: an empty cell
  // empties its field, and a maximum length that is not a whole number
  // leaves the file. Tried with an empty name, "abc" and "12" as lengths.
  // Risk: an empty name written as "", which the server reads as a name.
  it("takes a cell as if typed", () => {
    const outcome = pasted<ReadTag>(
      [{ as: "Lot", maxLength: 8 }, {}],
      {},
      columns,
      [
        ["", "n1", "String", "abc"],
        ["Note", "n2", "String", "12"],
      ],
      { row: 0, column: 0 },
    );

    expect(outcome.rows).toEqual([
      { as: undefined, address: "n1", type: "String", maxLength: undefined },
      { as: "Note", address: "n2", type: "String", maxLength: 12 },
    ]);
  });

  // Rule: a pasted source or target keeps the kind its row has - a datum's
  // name, a fixed value, a packet - and a fixed value keeps even an empty
  // text, as when typed. Tried with a name, a value, an empty value and a
  // packet target.
  // Risk: a fixed value turned into a datum's name by a paste.
  it("keeps the kind of a source or a target", () => {
    expect(sourcePaste<WriteTag>({ from: "Lot" }, "Batch")).toEqual({ from: "Batch" });
    expect(sourcePaste<WriteTag>({ value: "1" }, "2")).toEqual({ value: "2" });
    expect(sourcePaste<WriteTag>({ value: "1" }, "")).toEqual({ value: "" });
    expect(targetPaste({ toPacket: "Rows" }, "Lines")).toEqual({ toPacket: "Lines" });
  });
});
