import { useId, useState, type FormEvent } from "react";
import { auditActions, auditActionTexts, type AuditFilter } from "./audit";
import { useI18n } from "./i18n";
import { Button } from "./Button";
import { field, fieldLabel } from "./ui";

type Props = { draft: AuditFilter; onDraft: (next: AuditFilter) => void; active: number; onSearch: () => void; onClear: () => void };

// The filters in one row where they fit, on the ground with their names above them. On a
// phone they would fill the first screen before a single entry, so they fold behind a
// button that says how many are in force; it opens on its own when one is.
export function AuditFilters({ draft, onDraft, active, onSearch, onClear }: Props) {
  const { t } = useI18n();
  const id = useId();
  const [open, setOpen] = useState(active > 0);
  const set = (name: keyof AuditFilter) => (event: { target: { value: string } }) => onDraft({ ...draft, [name]: event.target.value });
  const search = (event: FormEvent) => {
    event.preventDefault();
    onSearch();
  };

  return (
    <div className="space-y-3">
      <Button type="button" look="secondary" sign="filter" className="w-full sm:hidden" aria-expanded={open} aria-controls={id} onClick={() => setOpen(!open)}>
        {t("audit.filters")}
        {active > 0 && <span className="font-mono text-label text-acid">{t("audit.filtersActive", { count: active })}</span>}
      </Button>
      <form
        id={id}
        onSubmit={search}
        className={`grid gap-3 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-[minmax(0,1.3fr)_minmax(0,1.3fr)_minmax(0,1fr)_minmax(0,0.8fr)_minmax(0,0.8fr)_auto] ${open ? "" : "max-sm:hidden"}`}
      >
        <label className={fieldLabel}>
          <span>{t("audit.from")}</span>
          <input type="datetime-local" step="1" className={field} value={draft.from} onChange={set("from")} />
        </label>
        <label className={fieldLabel}>
          <span>{t("audit.to")}</span>
          <input type="datetime-local" step="1" className={field} value={draft.to} onChange={set("to")} />
        </label>
        <label className={fieldLabel}>
          <span>{t("audit.action")}</span>
          <select className={field} value={draft.action} onChange={set("action")}>
            <option value="">{t("audit.anyAction")}</option>
            {auditActions.map((action) => (
              <option key={action} value={action}>
                {t(auditActionTexts[action])}
              </option>
            ))}
          </select>
        </label>
        <label className={fieldLabel}>
          <span>{t("audit.actor")}</span>
          <input className={field} value={draft.actor} onChange={set("actor")} />
        </label>
        <label className={fieldLabel}>
          <span>{t("audit.target")}</span>
          <input className={field} value={draft.target} onChange={set("target")} />
        </label>
        <div className="flex items-end gap-2 max-sm:[&>button]:flex-1">
          <Button type="submit" look="primary" sign="search">
            {t("audit.search")}
          </Button>
          <Button type="button" look="secondary" sign="noFilter" onClick={onClear}>
            {t("audit.clear")}
          </Button>
        </div>
      </form>
    </div>
  );
}
