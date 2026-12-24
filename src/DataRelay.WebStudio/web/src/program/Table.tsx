import { type ClipboardEvent, type ReactNode, useState } from "react";
import { type Translate, useI18n } from "../i18n";
import { Button } from "../Button";
import { cell, cellButton, note, notice } from "../ui";
import { numberField, textField, withoutRow, withRow } from "./edit";
import { type Appended, type Browsed, tagOf } from "./browse";
import type { Tag } from "./model";
import { useNodeDrop } from "./nodeDrop";
import { cellsToPaste, type ColumnPaste, pasted } from "./paste";
import { takesLength, usePieces } from "./pieces";

// What the forms of a program share: a table of rows, the choice of a PLC type.

// A PLC type chosen from the types of the station's controller, or typed
// when the page knows none.
export function PlcTypeCell({ value, onChange }: { value: string | undefined; onChange: (type: string | undefined) => void }) {
  const { t } = useI18n();
  const types = usePieces().types?.map((type) => type.name) ?? null;
  return types === null ? (
    <input aria-label={t("prog.form.plcType")} className={cell} value={value ?? ""} onChange={(event) => onChange(textField(event.target.value))} />
  ) : (
    <select aria-label={t("prog.form.plcType")} className={cell} value={value ?? ""} onChange={(event) => onChange(textField(event.target.value))}>
      <option value="" />
      {/* A type written by hand that is not in the list stays shown as it is, for the server to name. */}
      {[...(value && !types.includes(value) ? [value] : []), ...types].map((type) => (
        <option key={type} value={type}>
          {type}
        </option>
      ))}
    </select>
  );
}

// A table of rows of one kind, each removable, with one more to add.
// `arrays` says whether a dropped array is one row, as only a READ or a
// WRITE takes it, or one per element.
// Cells copied from a spreadsheet are pasted from the cell holding the
// cursor, each column taking its text as `paste` says; a single cell is
// pasted by the browser, as into any field. What was pasted stays below
// the table until the next paste. A table of tags also takes nodes dragged
// from the PLC panel, appended as `fromLeaves` says. On a phone each row is a
// block of its fields, each named above it, since the table would scroll out
// of sight; `actions` stand beside the button that adds a row.
export function Rows<T>({
  label,
  columns,
  rows,
  empty,
  cells,
  paste,
  fromLeaves,
  arrays = false,
  actions,
  onChange,
}: {
  label: string;
  columns: string[];
  rows: T[];
  empty: T;
  cells: (row: T, change: (row: T) => void) => ReactNode[];
  paste: ColumnPaste<T>[];
  fromLeaves?: (leaves: Browsed[]) => Appended<T>;
  arrays?: boolean;
  actions?: ReactNode;
  onChange: (rows: T[]) => void;
}) {
  const { t } = useI18n();
  const [said, setSaid] = useState<{ look: string; text: string } | null>(null);
  const drop = useNodeDrop(
    (leaves) => {
      if (!fromLeaves) {
        return { added: 0, present: 0, cut: false };
      }
      const { rows: next, ...added } = fromLeaves(leaves);
      onChange(next);
      return added;
    },
    { arrays },
  );

  const pasteCells = (event: ClipboardEvent) => {
    const place = event.target instanceof Element ? event.target.closest<HTMLElement>("td[data-column]") : null;
    const lines = cellsToPaste(event.clipboardData.getData("text/plain"));
    if (!place || !lines) {
      return;
    }
    event.preventDefault();
    const outcome = pasted(rows, empty, paste, lines, { row: Number(place.dataset.row), column: Number(place.dataset.column) });
    onChange(outcome.rows);
    const done = t("prog.paste.done", { count: outcome.lines });
    setSaid(
      outcome.columnsLeftOut > 0
        ? { look: notice, text: `${done} · ${t("prog.paste.columnsLeftOut", { count: outcome.columnsLeftOut })}` }
        : { look: note, text: done },
    );
  };

  return (
    <div className="space-y-1" {...(fromLeaves ? drop : {})}>
      <div className="sm:overflow-x-auto">
        <table className="w-full text-left text-small max-sm:block" onPaste={pasteCells}>
          <caption className="pb-1 text-left text-label text-text-muted max-sm:block">{label}</caption>
          <thead className="max-sm:sr-only">
            <tr>
              {columns.map((column) => (
                <th key={column} scope="col" className="px-1 text-label font-normal text-text-dim">
                  {column}
                </th>
              ))}
              <th />
            </tr>
          </thead>
          <tbody className="max-sm:block">
            {rows.map((row, index) => (
              // Rows have no identity of their own in the file: they are known by their place.
              <tr key={index} className="max-sm:block max-sm:space-y-1.5 max-sm:border-b max-sm:border-line max-sm:py-2">
                {cells(row, (next) => onChange(withRow(rows, index, next))).map((content, column) => (
                  <td key={columns[column] ?? column} className="px-1 py-0.5 align-top max-sm:block max-sm:px-0" data-row={index} data-column={column}>
                    {/* The column's name for the eye on a phone; each field carries its own for a screen reader. */}
                    <span aria-hidden="true" className="mb-0.5 block text-label text-text-dim sm:hidden">
                      {columns[column]}
                    </span>
                    {content}
                  </td>
                ))}
                <td className="px-1 py-0.5 align-top max-sm:block max-sm:px-0 max-sm:text-right">
                  <button type="button" className={cellButton} aria-label={t("prog.form.remove")} onClick={() => onChange(withoutRow(rows, index))}>
                    ×
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-start gap-2 pt-1">
        <Button type="button" look="add" sign="add" onClick={() => onChange([...rows, empty])}>
          {t("prog.form.add")}
        </Button>
        {actions}
      </div>
      {said && (
        <p role="status" className={said.look}>
          {said.text}
        </p>
      )}
    </div>
  );
}

// A tag's own cells, the same wherever a tag is written: a READ, a WRITE,
// a start condition, the answer. Only a READ or a WRITE takes an array.
export function tagCells<T extends Tag>(tag: T, change: (tag: T) => void, t: Translate, arrays = false): ReactNode[] {
  return [
    <NodeCell key="node" tag={tag} change={change} arrays={arrays} />,
    <PlcTypeCell key="type" value={tag.type} onChange={(type) => change({ ...tag, type })} />,
    tag.elements === undefined ? (
      <MaxLengthCell key="maxLength" tag={tag} change={change} t={t} />
    ) : (
      <ArrayCell key="maxLength" tag={tag} change={change} t={t} />
    ),
  ];
}

function MaxLengthCell<T extends Tag>({ tag, change, t }: { tag: T; change: (tag: T) => void; t: Translate }) {
  return (
    <input
      type="number"
      aria-label={t("prog.form.maxLength")}
      title={t("prog.form.maxLength")}
      className={cell}
      value={tag.maxLength ?? ""}
      onChange={(event) => change({ ...tag, maxLength: numberField(event.target.value) })}
    />
  );
}

// An array tag's elements and the first of them taken, counted from 0
// whatever bounds the PLC declares, so a part of an array is a tag too; an
// array of texts keeps the length of each. Elements cleared while typing
// leave the row an array, until it is saved without them.
function ArrayCell<T extends Tag>({ tag, change, t }: { tag: T; change: (tag: T) => void; t: Translate }) {
  const pieces = usePieces();
  const numberInput = (field: "elements" | "start", label: string) => (
    <input
      type="number"
      aria-label={label}
      title={label}
      placeholder={field === "start" ? "0" : undefined}
      min={field === "start" ? 0 : 1}
      max={field === "start" ? undefined : (pieces.mostElements ?? undefined)}
      className={cell}
      value={tag[field] ?? ""}
      onChange={(event) => change({ ...tag, [field]: numberField(event.target.value) ?? null })}
    />
  );
  return (
    <div className="flex items-center gap-1">
      <span className="font-mono text-small text-text-dim">×</span>
      {numberInput("elements", t("prog.form.elements"))}
      {numberInput("start", t("prog.form.start"))}
      {/* With no types known the length is typed by hand, as the type is. */}
      {(pieces.types === null || takesLength(pieces, tag.type)) && <MaxLengthCell tag={tag} change={change} t={t} />}
    </div>
  );
}

// A tag's node, typed or dropped from the PLC panel: a dropped variable
// fills the node, type and length of this one tag, and more than one, an
// array's elements too, is refused rather than guessed at. Wide enough for a
// usual `Block.Member` beside the PLC panel at a desktop's width, and
// on a phone no wider than its column; a longer one scrolls in its field.
function NodeCell<T extends Tag>({ tag, change, arrays }: { tag: T; change: (tag: T) => void; arrays: boolean }) {
  const { t } = useI18n();
  const drop = useNodeDrop(
    (leaves) => {
      if (leaves.length > 1) {
        return "onlyOne";
      }
      if (leaves.length === 1) {
        change({ ...tag, ...tagOf(leaves[0].node) });
      }
      return { added: leaves.length, present: 0, cut: false };
    },
    { limit: 2, arrays },
  );
  return (
    <input
      aria-label={t("prog.form.address")}
      className={`${cell} font-mono sm:min-w-[18rem]`}
      value={tag.address ?? ""}
      onChange={(event) => change({ ...tag, address: textField(event.target.value) })}
      {...drop}
    />
  );
}
