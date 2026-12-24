import { useId, useState } from "react";
import { auditActionTexts, changeField, changeValue, viaText, type AuditFound } from "./audit";
import type { FieldPieces } from "./fieldPath";
import { countdown, list } from "./format";
import { useI18n } from "./i18n";
import { ledgerCell, ledgerNumber, ledgerRow } from "./Ledger";
import { OpenSign } from "./OpenSign";
import { ScrollBox } from "./ScrollBox";
import { StatusMark } from "./StatusMark";
import { caption, facts } from "./ui";

type Props = { found: AuditFound; pieces: FieldPieces };

// The columns of the audit's ledger, which the detail spans whole.
const auditColumns = 5;

// One entry in the audit's ledger: its number, when, what, who and on what, so entries
// compare down a column. Its action is the button, stretched over the row, that opens
// everything else it records under it; several stay open, so two changes can be read
// side by side. An entry whose text no longer matches its hash carries a diamond, a pink
// rule and the sentence that says so, never colour alone.
export function AuditRow({ found, pieces }: Props) {
  const { language, t } = useI18n();
  const [open, setOpen] = useState(false);
  const detail = useId();
  const { entry, intact } = found;
  const when = new Intl.DateTimeFormat(language, { dateStyle: "short", timeStyle: "medium" }).format(new Date(entry.time));
  const rule = intact ? "" : "border-l-2 border-l-hot";

  return (
    <>
      <tr className={`${ledgerRow} xl:align-middle ${intact ? "" : "max-xl:border-l-2 max-xl:border-l-hot max-xl:pl-3"}`}>
        <td className={`${ledgerNumber} max-xl:order-2 ${intact ? "" : "xl:border-l-2 xl:border-l-hot"}`}>
          <span className="inline-flex items-center gap-2">
            {!intact && <StatusMark shape="diamond" className="text-hot" />}
            <span className="max-xl:hidden">{entry.sequence}</span>
            <span className="xl:hidden">{t("audit.sequence", { sequence: entry.sequence })}</span>
          </span>
        </td>
        <td className={`${ledgerCell} whitespace-nowrap font-mono text-label text-text-muted max-xl:order-3`}>{when}</td>
        <td className={`${ledgerCell} max-xl:order-1 max-xl:basis-full xl:min-w-56`}>
          <h4 className="text-row font-semibold text-text">
            <button
              type="button"
              aria-expanded={open}
              aria-controls={open ? detail : undefined}
              onClick={() => setOpen(!open)}
              className="inline-flex min-h-8 items-center gap-3 text-left after:absolute after:inset-0 after:content-[''] finger:min-h-11"
            >
              {t(auditActionTexts[entry.action])}
              <OpenSign open={open} />
            </button>
          </h4>
          {!intact && <p className="text-small font-medium text-hot">{t("audit.altered")}</p>}
          {entry.reason !== null && <p className="line-clamp-1 text-small text-text-muted [overflow-wrap:anywhere]">{entry.reason}</p>}
        </td>
        <td className={`${ledgerCell} text-small text-text max-xl:order-4 xl:whitespace-nowrap`}>
          {entry.actor.name ?? "—"} · {viaText(t, entry.actor.via)}
        </td>
        <td className={`${ledgerCell} break-all font-mono text-label text-text-muted max-xl:order-5 ${entry.target === null ? "max-xl:hidden" : ""}`}>
          {entry.target ?? <span className="text-text-dim">—</span>}
        </td>
      </tr>
      {open && (
        <tr id={detail} className={`border-b border-line bg-plate max-xl:block ${rule}`}>
          <td colSpan={auditColumns} className="px-3 py-4 max-xl:block">
            <EntryDetail found={found} pieces={pieces} />
          </td>
        </tr>
      )}
    </>
  );
}

// Everything the entry records: who and from where, on what, why, and each value before
// and after.
function EntryDetail({ found, pieces }: Props) {
  const { language, t } = useI18n();
  const { entry } = found;
  const join = (items: string[]) => list(items, language);
  const detail =
    entry.action === "LockedOut" && entry.detail !== null && /^\d+$/.test(entry.detail)
      ? t("audit.lockedFor", { duration: countdown(Number(entry.detail) * 1000, language) })
      : entry.detail;

  return (
    <div className="space-y-4">
      {/* A reason or a detail breaks anywhere, so a long hash in it never widens the page. */}
      <dl className={facts}>
        <dt className="text-text-dim">{t("audit.actor")}</dt>
        <dd className="break-all text-text">
          {entry.actor.name ?? "—"} · {viaText(t, entry.actor.via)}
          {entry.actor.address !== null && ` · ${entry.actor.address}`}
        </dd>
        {entry.target !== null && (
          <>
            <dt className="text-text-dim">{t("audit.target")}</dt>
            <dd className="break-all text-text">{entry.target}</dd>
          </>
        )}
        {entry.reason !== null && (
          <>
            <dt className="text-text-dim">{t("audit.reason")}</dt>
            <dd className="wrap-anywhere text-text">{entry.reason}</dd>
          </>
        )}
        {detail !== null && (
          <>
            <dt className="text-text-dim">{t("audit.detail")}</dt>
            <dd className="wrap-anywhere text-text">{detail}</dd>
          </>
        )}
        {entry.refers !== null && (
          <>
            <dt className="text-text-dim">{t("audit.refers")}</dt>
            <dd className="text-text">{t("audit.sequence", { sequence: entry.refers })}</dd>
          </>
        )}
      </dl>

      {entry.changes !== null && entry.changes.length > 0 && (
        <div className="space-y-3">
          <p className={`${caption} uppercase`}>{t("audit.changes", { count: entry.changes.length })}</p>
          <ul className="space-y-4">
            {entry.changes.map((change) => (
              <li key={change.field} className="space-y-1.5">
                <p className="text-small font-medium text-text" title={change.field}>
                  {changeField(t, entry.action, change.field, pieces)}
                </p>
                <div className="grid gap-2 sm:grid-cols-2">
                  <ChangeSide label={t("audit.before")} text={changeValue(t, change.field, change.before, join)} after={false} />
                  <ChangeSide label={t("audit.after")} text={changeValue(t, change.field, change.after, join)} after />
                </div>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

// A whole station added or deleted is one value of many lines: it scrolls in its own
// box rather than stretching the page, the value before quieter than the one after.
function ChangeSide({ label, text, after }: { label: string; text: string; after: boolean }) {
  return (
    <div className="min-w-0 space-y-0.5">
      <span className={caption}>{label}</span>
      <ScrollBox className="max-h-64 border border-line bg-ground px-3 py-2">
        <pre className={`whitespace-pre-wrap break-all font-mono text-label ${after ? "text-text" : "text-text-muted"}`}>{text}</pre>
      </ScrollBox>
    </div>
  );
}
