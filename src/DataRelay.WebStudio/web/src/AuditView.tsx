import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import { noFilter, readAudit, verifyAudit, type AuditFilter, type AuditFound } from "./audit";
import { AuditFilters } from "./AuditFilters";
import { AuditEntries } from "./AuditEntries";
import { readAuditCopy, type AuditCopyView } from "./auditCopy/auditCopy";
import { useFieldPieces } from "./fieldPath";
import { useI18n } from "./i18n";
import { IntegrityPlate, type Check } from "./IntegrityPlate";
import { PageFrame } from "./PageFrame";
import { Problem } from "./Problem";
import { Button } from "./Button";
import { hint } from "./ui";

type Props = { onCopySetUp: (() => void) | null; children?: ReactNode };

// The audit log for whoever audits it: the chain checked whole as the page opens, and
// whether the log is copied elsewhere, since whether the log still holds is the first
// thing an auditor asks; then the entries newest first, narrowed by the filters, a page
// at a time. An entry whose text no longer matches its hash is marked where it stands
// and counted above the list, so it cannot pass unseen.
export function AuditView({ onCopySetUp, children }: Props) {
  const { t } = useI18n();
  const pieces = useFieldPieces();
  const [check, setCheck] = useState<Check>({ state: "running" });
  const [copy, setCopy] = useState<AuditCopyView | null>(null);
  const [draft, setDraft] = useState<AuditFilter>(noFilter);
  const [filter, setFilter] = useState<AuditFilter>(noFilter);
  const [entries, setEntries] = useState<AuditFound[] | null>(null);
  const [next, setNext] = useState<string | null>(null);
  const [unreadable, setUnreadable] = useState(false);
  // The latest read only: an older one answering late must not replace the
  // list the auditor asked for after it.
  const reading = useRef(0);

  // The page opens with the check already running; only asking again has
  // to say so first.
  const verify = useCallback(() => {
    void verifyAudit().then((result) => setCheck(result === null ? { state: "failed" } : { state: "done", result }));
  }, []);
  const verifyAgain = () => {
    setCheck({ state: "running" });
    verify();
  };

  const load = useCallback((wanted: AuditFilter, before: string | null) => {
    const ticket = ++reading.current;
    void readAudit(wanted, before).then((page) => {
      if (ticket !== reading.current) {
        return;
      }
      setUnreadable(page === null);
      if (page !== null) {
        setEntries((shown) => (before === null || shown === null ? page.entries : [...shown, ...page.entries]));
        setNext(page.next);
      }
    });
  }, []);

  useEffect(verify, [verify]);
  useEffect(() => load(filter, null), [load, filter]);
  // A copy whose state cannot be read leaves its half out rather than guess it.
  useEffect(() => {
    void readAuditCopy().then(setCopy);
  }, []);

  // A new search empties the list at once, so neither its entries nor the
  // page to go back from can be taken for the new search's.
  const show = (wanted: AuditFilter) => {
    setEntries(null);
    setNext(null);
    setFilter(wanted);
  };
  const clear = () => {
    setDraft(noFilter);
    show({ ...noFilter });
  };
  const altered = entries?.filter((found) => !found.intact).length ?? 0;
  const active = Object.values(filter).filter((value) => value !== "").length;

  return (
    <PageFrame title={t("nav.audit")} intro={t("audit.intro")}>
      {children}
      <IntegrityPlate check={check} copy={copy} onVerify={verifyAgain} onCopySetUp={onCopySetUp} />
      <AuditFilters draft={draft} onDraft={setDraft} active={active} onSearch={() => show({ ...draft })} onClear={clear} />

      {unreadable && <Problem>{t("audit.unreadable")}</Problem>}
      {altered > 0 && <Problem>{t("audit.alteredShown", { count: altered })}</Problem>}

      {entries !== null && (
        <div className="space-y-4">
          <AuditEntries entries={entries} pieces={pieces} />
          {entries.length === 0 && (
            <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
              <p className={hint}>{t("audit.none")}</p>
              {active > 0 && (
                <Button type="button" look="secondary" sign="noFilter" onClick={clear}>
                  {t("audit.clear")}
                </Button>
              )}
            </div>
          )}
          {next !== null && (
            <Button type="button" look="secondary" sign="down" className="max-sm:w-full" onClick={() => load(filter, next)}>
              {t("audit.more")}
            </Button>
          )}
        </div>
      )}
    </PageFrame>
  );
}
