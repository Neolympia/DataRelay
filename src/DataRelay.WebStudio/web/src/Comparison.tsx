import { indented, lineDiff, type Compared, type Line, visible } from "./compare";
import { useFieldPath } from "./fieldPath";
import { useI18n } from "./i18n";
import { ScrollBox } from "./ScrollBox";
import { hint, windowMiddle } from "./ui";

// What each side of a comparison is called, in the reader's language.
type Sides = { before: string; after: string };

type Props = {
  // The element that names the table.
  labelledBy: string;
  sides: Sides;
  differences: Compared[];
  // Said in place of the table while the two sides are the same.
  same: string;
  // The station's text that names the steps of the paths.
  station: unknown;
};

const columns = "sm:grid sm:grid-cols-[2fr_3fr_3fr] sm:gap-x-3";
// On a phone the columns stack, each value under a label of its own; a screen reader has the headers.
const stackedLabel = "font-mono text-label uppercase text-text-dim sm:hidden";

// What differs between two texts of a station, field by field, the one that goes on the
// left and the one that comes on the right. Fields are named as configuration errors
// name them, so a difference and a problem about the same field look alike.
export function Comparison({ labelledBy, sides, differences, same, station }: Props) {
  const { t } = useI18n();
  const field = useFieldPath({ path: "", node: station });

  if (differences.length === 0) {
    return <p className={hint}>{same}</p>;
  }

  return (
    <ScrollBox className={windowMiddle}>
      <div role="table" aria-labelledby={labelledBy} className="text-left text-small">
        <div role="rowgroup">
          <div role="row" className={`sr-only sm:not-sr-only ${columns} pb-2 text-label uppercase text-text-dim`}>
            <span role="columnheader">{t("compare.field")}</span>
            <span role="columnheader">{sides.before}</span>
            <span role="columnheader">{sides.after}</span>
          </div>
        </div>
        <div role="rowgroup" className="divide-y divide-line border-t border-line">
          {differences.map((difference) => (
            <Row key={difference.path} name={field(difference.path)} sides={sides} difference={difference} />
          ))}
        </div>
      </div>
    </ScrollBox>
  );
}

function Row({ name, sides, difference }: { name: string; sides: Sides; difference: Compared }) {
  const { path, before, after } = difference;
  const both = before !== null && after !== null ? [indented(before), indented(after)] : [null, null];
  // Two objects or lists: the lines both have read dim, those that change in full.
  const lines = both[0] !== null && both[1] !== null ? lineDiff(both[0].split("\n"), both[1].split("\n")) : null;
  return (
    <div role="row" className={`space-y-1 py-2 ${columns} sm:space-y-0`}>
      <span role="cell" className="block break-words font-sans text-small text-text" title={visible(path)}>
        {visible(name)}
      </span>
      <span aria-hidden="true" className={`block pt-1 ${stackedLabel}`}>
        {sides.before}
      </span>
      <Value json={before} lines={lines?.before ?? null} />
      <span aria-hidden="true" className={`block pt-1 ${stackedLabel}`}>
        {sides.after}
      </span>
      <Value json={after} lines={lines?.after ?? null} />
    </div>
  );
}

// A value that is an object or a list is indented, a key to a line, so it breaks between
// keys rather than in the middle of a word; a single value stays on its line.
function Value({ json, lines }: { json: string | null; lines: Line[] | null }) {
  const { t } = useI18n();

  if (json === null) {
    return (
      <span role="cell" className="block font-sans text-small text-text-dim">
        {t("compare.absent")}
      </span>
    );
  }
  const shown = indented(json);
  return (
    <span role="cell" className="block font-mono text-label text-text">
      {lines !== null ? (
        <pre className="whitespace-pre-wrap break-words">
          {lines.map((line, at) => (
            <span key={at} className={`block border-l-2 pl-2 ${line.changed ? "border-cyan text-text" : "border-transparent text-text-dim"}`}>
              {line.text}
            </span>
          ))}
        </pre>
      ) : shown === null ? (
        <span className="break-all">{visible(json)}</span>
      ) : (
        <pre className="whitespace-pre-wrap break-words">{shown}</pre>
      )}
    </span>
  );
}
