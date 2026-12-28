import { indented, inlineDiff, unifiedLines, type UnifiedLine, visible } from "./compare";
import { useI18n } from "./i18n";
import { ScrollBox } from "./ScrollBox";

// One change of an entry in the reader's words; null is a side with no value.
export type ShownChange = { field: string; name: string; before: string | null; after: string | null };

// The longest value written inside a row; a longer one is counted there and read under it.
const longestInRow = 200;

const linesOf = (value: string | null) => (value === null ? [] : (indented(value) ?? visible(value)).split("\n"));

export function isLong({ before, after }: ShownChange): boolean {
  return [before, after].some((value) => value !== null && (value.length > longestInRow || linesOf(value).length > 1));
}

// What went out is struck through and what came in is bold, so neither is told by its colour
// alone; under forced colours, which drop the fields, what came in is underlined.
const removedWords = "box-decoration-clone bg-hot/40 px-1 py-px text-text line-through decoration-hot-raised";
const addedWords = "box-decoration-clone bg-acid px-1 py-px font-semibold text-on-bright no-underline forced-colors:underline";

// A change as one line of its entry's row: what both sides share is written once, with what
// went out and what came in where they part. A long value is only counted in lines.
export function ChangeInRow({ change }: { change: ShownChange }) {
  return (
    <li className="font-mono text-label leading-code [overflow-wrap:anywhere]">
      {/* Over the row's button, so the name gives its field and a value can be selected and copied. */}
      <span className="relative z-10 text-text">
        <span className="text-text-muted" title={visible(change.field)}>
          {change.name}
        </span>{" "}
        {isLong(change) ? <LineCount change={change} /> : <Words change={change} />}
      </span>
    </li>
  );
}

// A screen reader hears each side whole: the pieces of one, out of their value, mean nothing.
function Words({ change }: { change: ShownChange }) {
  const { t } = useI18n();
  const before = change.before === null ? null : visible(change.before);
  const after = change.after === null ? null : visible(change.after);
  if (before === null && after === null) {
    return <span className="text-text-dim">—</span>;
  }
  const { start, removed, added, end } = inlineDiff(before ?? "", after ?? "");

  return (
    <>
      <span className="sr-only">
        {before !== null && `${t("audit.before")} ${before} `}
        {after !== null && `${t("audit.after")} ${after}`}
      </span>
      <span aria-hidden="true">
        {start}
        {removed !== "" && <del className={removedWords}>{removed}</del>}
        {added !== "" && <ins className={addedWords}>{added}</ins>}
        {end}
      </span>
    </>
  );
}

function LineCount({ change }: { change: ShownChange }) {
  const { t } = useI18n();
  const lines = unifiedLines(linesOf(change.before), linesOf(change.after));
  const count = (side: UnifiedLine["side"]) => lines.filter((line) => line.side === side).length;
  const removed = count("removed");
  const added = count("added");

  return (
    <span className="inline-flex flex-wrap gap-1">
      {removed > 0 && <span className="border border-hot px-1 text-hot">{t("audit.linesRemoved", { count: removed })}</span>}
      {added > 0 && <span className="border border-acid px-1 text-acid">{t("audit.linesAdded", { count: added })}</span>}
    </span>
  );
}

const lineLooks: Record<UnifiedLine["side"], { sign: string; line: string; mark: string }> = {
  removed: { sign: "−", line: "bg-hot/15", mark: "text-hot-raised" },
  added: { sign: "+", line: "bg-acid/10", mark: "text-acid" },
  same: { sign: " ", line: "text-text-muted", mark: "" },
};

// A long value under its entry's row, line by line with the sign of each. A whole station
// added or deleted is one value of many lines: it scrolls in its own box rather than
// stretching the page.
export function ChangeInLines({ change }: { change: ShownChange }) {
  return (
    <li className="space-y-1.5">
      <p className="text-small font-medium text-text" title={visible(change.field)}>
        {change.name}
      </p>
      <ScrollBox className="max-h-96 border border-line bg-ground">
        <pre className="font-mono text-label leading-code text-text">
          {unifiedLines(linesOf(change.before), linesOf(change.after)).map(({ text, side }, at) => (
            <span key={at} className={`grid grid-cols-[2rem_minmax(0,1fr)] ${lineLooks[side].line}`}>
              <span className={`text-center ${lineLooks[side].mark}`}>{lineLooks[side].sign}</span>
              <span className="whitespace-pre-wrap pr-3 [overflow-wrap:anywhere]">{text}</span>
            </span>
          ))}
        </pre>
      </ScrollBox>
    </li>
  );
}
