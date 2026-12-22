import type { ReactNode } from "react";
import { indented, lineDiff, type Line } from "./compare";
import { useFieldPath } from "./fieldPath";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import type { Difference } from "./stations";
import { hint, secondary, windowFrame, windowTitle, windowWide } from "./ui";

type Props = { title: ReactNode; differences: Difference[]; station: unknown; onClose: () => void };

const columns = "sm:grid sm:grid-cols-[2fr_3fr_3fr] sm:gap-x-3";
// On a phone the columns stack, each value under a label of its own; a screen reader has the headers.
const stackedLabel = "font-mono text-label uppercase text-text-dim sm:hidden";

// What differs between what runs and the file, field by field. Only to
// read: applying stays beside it on the station's page, in one place.
// Fields are named as configuration errors name them, so a difference and a
// problem about the same field look alike; station is the file, which
// names the steps.
export function CompareDialog({ title, differences, station, onClose }: Props) {
  const { t } = useI18n();
  const field = useFieldPath({ path: "", node: station });

  return (
    <Modal onClose={onClose} labelledBy="compare-title" className={`flex max-h-[85vh] ${windowWide} flex-col gap-4 ${windowFrame}`}>
      <div className="space-y-1">
        <h2 id="compare-title" className={windowTitle}>
          {title}
        </h2>
        {differences.length > 0 && <p className="font-mono text-label uppercase text-text-muted">{t("compare.count", { count: differences.length })}</p>}
      </div>
      {differences.length === 0 ? (
        <p className={hint}>{t("compare.none")}</p>
      ) : (
        <div role="table" aria-labelledby="compare-title" className="min-h-0 overflow-auto text-left text-small">
          <div role="rowgroup">
            <div role="row" className={`sr-only sm:not-sr-only ${columns} pb-2 text-label uppercase text-text-dim`}>
              <span role="columnheader">{t("compare.field")}</span>
              <span role="columnheader">{t("compare.online")}</span>
              <span role="columnheader">{t("compare.offline")}</span>
            </div>
          </div>
          <div role="rowgroup" className="divide-y divide-line border-t border-line">
            {differences.map((difference) => (
              <Row key={difference.path} name={field(difference.path)} path={difference.path} online={difference.online} offline={difference.offline} />
            ))}
          </div>
        </div>
      )}
      <div className="flex justify-end">
        <button type="button" className={secondary} onClick={onClose}>
          {t("compare.close")}
        </button>
      </div>
    </Modal>
  );
}

function Row({ name, path, online, offline }: { name: string; path: string; online: string | null; offline: string | null }) {
  const { t } = useI18n();
  const both = online !== null && offline !== null ? [indented(online), indented(offline)] : [null, null];
  // Two objects or lists: the lines both have read dim, those that change in full.
  const lines = both[0] !== null && both[1] !== null ? lineDiff(both[0].split("\n"), both[1].split("\n")) : null;
  return (
    <div role="row" className={`space-y-1 py-2 ${columns} sm:space-y-0`}>
      <span role="cell" className="block break-words font-sans text-small text-text" title={path}>
        {name}
      </span>
      <span aria-hidden="true" className={`block pt-1 ${stackedLabel}`}>
        {t("compare.online")}
      </span>
      <Value json={online} lines={lines?.before ?? null} />
      <span aria-hidden="true" className={`block pt-1 ${stackedLabel}`}>
        {t("compare.offline")}
      </span>
      <Value json={offline} lines={lines?.after ?? null} />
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
        <span className="break-all">{json}</span>
      ) : (
        <pre className="whitespace-pre-wrap break-words">{shown}</pre>
      )}
    </span>
  );
}
