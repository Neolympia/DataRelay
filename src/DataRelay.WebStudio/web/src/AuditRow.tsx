import { useId, useState } from "react";
import { auditActionTexts, changeField, changeValue, failureActions, quietActions, viaText, wayInText, type AuditActor, type AuditFound } from "./audit";
import { ChangeInLines, ChangeInRow, isLong, type ShownChange } from "./AuditChange";
import { visible } from "./compare";
import type { FieldPieces } from "./fieldPath";
import { countdown, list } from "./format";
import { useI18n } from "./i18n";
import { OpenSign } from "./OpenSign";
import { StatusMark } from "./StatusMark";
import { facts } from "./ui";

type Props = { found: AuditFound; pieces: FieldPieces };

// The most changes a closed row lists, since a station saved for the first time changes
// dozens. One more than these is listed too: the line that counts it is as tall as it is.
const changesInRow = 6;

// One entry of the audit log: when, what on what and why, who and its number, then what
// changed, readable without opening anything. Its action is the button, stretched over the
// row, that opens the rest under it; several stay open, so two entries can be read together.
// A sign-in is quieter than a change, since there are many more of them. An entry whose text
// no longer matches its hash carries a diamond, a pink rule and the sentence that says so,
// never colour alone.
export function AuditRow({ found, pieces }: Props) {
  const { language, t } = useI18n();
  const [open, setOpen] = useState(false);
  const detailId = useId();
  const { entry, intact } = found;
  const quiet = quietActions.has(entry.action);
  const time = new Intl.DateTimeFormat(language, { timeStyle: "medium" }).format(new Date(entry.time));
  const value = (field: string, side: string | null) => changeValue(t, field, side, (items) => list(items, language));
  const changes = (entry.changes ?? []).map(({ field, before, after }): ShownChange => ({
    field,
    name: visible(changeField(t, entry.action, field, pieces)),
    before: value(field, before),
    after: value(field, after),
  }));
  const listed = open || changes.length === changesInRow + 1 ? changes : changes.slice(0, changesInRow);
  const target = useTarget(entry);
  const tone = failureActions.has(entry.action) ? "text-hot" : quiet ? "text-text-muted" : "text-text";

  return (
    <li className={`border-b border-line ${intact ? "" : "border-l-2 border-l-hot"}`}>
      <div
        className={`relative grid grid-cols-[auto_minmax(0,1fr)] items-baseline gap-x-4 gap-y-1 px-1 transition-colors hover:bg-plate finger:min-h-11 sm:grid-cols-[6rem_minmax(0,1fr)_auto] ${intact ? "" : "pl-3"} ${quiet ? "py-1.5" : "py-2.5"}`}
      >
        <time dateTime={entry.time} className={`font-mono text-label ${quiet ? "text-text-dim" : "text-text-muted"}`}>
          {time}
        </time>
        <div className="space-y-1 max-sm:order-last max-sm:col-span-2">
          <div className="flex flex-wrap items-baseline gap-x-2.5">
            <h5 className={`text-row ${quiet ? "" : "font-semibold"} ${tone}`}>
              <button
                type="button"
                aria-expanded={open}
                aria-controls={open ? detailId : undefined}
                onClick={() => setOpen(!open)}
                className="text-left after:absolute after:inset-0 after:content-['']"
              >
                {!intact && <StatusMark shape="diamond" className="mr-2 inline text-hot" />}
                {t(auditActionTexts[entry.action])}
              </button>
            </h5>
            {target !== null && (
              <span className={`font-mono text-label [overflow-wrap:anywhere] ${quiet || entry.target === null ? "text-text-muted" : "text-acid"}`}>
                {target}
              </span>
            )}
            {entry.reason !== null && <span className="line-clamp-2 text-small text-text-muted [overflow-wrap:anywhere]">{visible(entry.reason)}</span>}
          </div>
          {!intact && <p className="text-small font-medium text-hot">{t("audit.altered")}</p>}
          {listed.length > 0 && (
            <ul className="space-y-1">
              {listed.map((change) => (
                <ChangeInRow key={change.field} change={change} />
              ))}
            </ul>
          )}
          {listed.length < changes.length && (
            <p className="font-mono text-label text-text-muted">{t("audit.moreChanges", { count: changes.length - listed.length })}</p>
          )}
        </div>
        <p className="flex items-center justify-end gap-3 text-right font-mono text-label text-text-dim">
          <span className="[overflow-wrap:anywhere] sm:max-w-64">
            <Actor actor={entry.actor} /> · {t("audit.sequence", { sequence: entry.sequence })}
          </span>
          <OpenSign open={open} />
        </p>
      </div>
      {open && (
        <div id={detailId} className="space-y-4 bg-plate px-3 py-4 sm:pl-[7.25rem]">
          <EntryFacts found={found} />
          {changes.some(isLong) && (
            <ul className="space-y-4">
              {changes.filter(isLong).map((change) => (
                <ChangeInLines key={change.field} change={change} />
              ))}
            </ul>
          )}
        </div>
      )}
    </li>
  );
}

// What an entry is about. A wrong password for a name no account has comes without the name,
// and its entry says so: the server does not keep what was typed there.
function useTarget({ action, target }: AuditFound["entry"]): string | null {
  const { t } = useI18n();
  if (target !== null) {
    return visible(target);
  }
  return action === "WrongPassword" || action === "LockedOut" ? t("audit.unknownName") : null;
}

// Who acted: the name as it was written, kept apart from the text around it, and the way in
// under a frame of its own. A name is chosen by whoever makes the account, so one that reads
// "DataRelay itself" must not look like DataRelay's own.
function Actor({ actor }: { actor: AuditActor }) {
  const { t } = useI18n();
  const wayIn = wayInText(t, actor);
  return (
    <>
      {actor.name !== null && <bdi translate="no">{visible(actor.name)}</bdi>}
      {actor.name !== null && wayIn !== null && " "}
      {wayIn !== null && <span className="border border-line px-1 text-text-muted">{wayIn}</span>}
    </>
  );
}

// Everything the entry records beside its changes: who and from where, on what and why.
function EntryFacts({ found: { entry } }: { found: AuditFound }) {
  const { language, t } = useI18n();
  const target = useTarget(entry);
  const detail =
    entry.action === "LockedOut" && entry.detail !== null && /^\d+$/.test(entry.detail)
      ? t("audit.lockedFor", { duration: countdown(Number(entry.detail) * 1000, language) })
      : entry.detail;

  return (
    // A reason or a detail breaks anywhere, so a long hash in it never widens the page.
    <dl className={facts}>
      <dt className="text-text-dim">{t("audit.actor")}</dt>
      <dd className="break-all text-text">
        {entry.actor.name === null ? "—" : <bdi translate="no">{visible(entry.actor.name)}</bdi>} · {viaText(t, entry.actor.via)}
        {entry.actor.address !== null && ` · ${entry.actor.address}`}
      </dd>
      {target !== null && (
        <>
          <dt className="text-text-dim">{t("audit.target")}</dt>
          <dd className="break-all text-text">{target}</dd>
        </>
      )}
      {entry.reason !== null && (
        <>
          <dt className="text-text-dim">{t("audit.reason")}</dt>
          <dd className="wrap-anywhere text-text">{visible(entry.reason)}</dd>
        </>
      )}
      {detail !== null && (
        <>
          <dt className="text-text-dim">{t("audit.detail")}</dt>
          <dd className="wrap-anywhere text-text">{visible(detail)}</dd>
        </>
      )}
      {entry.refers !== null && (
        <>
          <dt className="text-text-dim">{t("audit.refers")}</dt>
          <dd className="text-text">{t("audit.sequence", { sequence: entry.refers })}</dd>
        </>
      )}
    </dl>
  );
}
