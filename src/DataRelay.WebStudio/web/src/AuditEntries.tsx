import { useId } from "react";
import type { AuditFound } from "./audit";
import { AuditRow } from "./AuditRow";
import type { FieldPieces } from "./fieldPath";
import { useI18n } from "./i18n";
import { ListTitle } from "./Ledger";

type Props = { entries: AuditFound[]; pieces: FieldPieces };

// The entries read so far, in the log's order, under the day each was written on, so a row
// says only the time. A day comes back under a second title where the computer's clock was
// moved: the order is the log's, never the clock's.
export function AuditEntries({ entries, pieces }: Props) {
  const { language, t } = useI18n();
  const id = useId();
  const day = new Intl.DateTimeFormat(language, { dateStyle: "long" });
  const days: { name: string; entries: AuditFound[] }[] = [];
  for (const found of entries) {
    const name = day.format(new Date(found.entry.time));
    const last = days.at(-1);
    if (last?.name === name) {
      last.entries.push(found);
    } else {
      days.push({ name, entries: [found] });
    }
  }

  return (
    <section aria-labelledby={id} className="space-y-6">
      <ListTitle id={id} title={t("audit.entries")} count={entries.length} />
      {days.map((each, at) => (
        <Day key={at} name={each.name} entries={each.entries} pieces={pieces} />
      ))}
    </section>
  );
}

function Day({ name, entries, pieces }: Props & { name: string }) {
  const id = useId();

  return (
    <div className="space-y-2">
      <h4 id={id} className="font-display text-block-title font-bold uppercase text-text">
        {name}
      </h4>
      <ol aria-labelledby={id} className="border-t border-line">
        {/* A tampered log can hold the same sequence twice. */}
        {entries.map((found, index) => (
          <AuditRow key={`${found.entry.sequence}:${index}`} found={found} pieces={pieces} />
        ))}
      </ol>
    </div>
  );
}
