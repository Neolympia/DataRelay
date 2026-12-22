import { useI18n } from "../i18n";
import { kindTexts, sourceKind, type SourceKind, targetKind, type TargetKind, withSource, withTarget } from "./edit";
import type { Source } from "./model";
import { cell } from "../ui";

// Where a row's value comes from: a datum, a constant or, for a procedure's
// input, a key of a packet.
export function SourceCell<T extends Source & { fromPacket?: string }>({ row, kinds, onChange }: { row: T; kinds: SourceKind[]; onChange: (row: T) => void }) {
  const { t } = useI18n();
  const kind = sourceKind(row);
  return (
    <span className="flex gap-1">
      <select
        aria-label={t("prog.form.sourceKind")}
        className={cell}
        value={kind}
        onChange={(event) => onChange(withSource(row, event.target.value as SourceKind, row[kind] ?? ""))}
      >
        {kinds.map((each) => (
          <option key={each} value={each}>
            {t(kindTexts[each])}
          </option>
        ))}
      </select>
      <input
        aria-label={t("prog.form.source")}
        className={cell}
        value={row[kind] ?? ""}
        onChange={(event) => onChange(withSource(row, kind, event.target.value))}
      />
    </span>
  );
}

// Where a procedure's output goes: a datum or a key of the packet it hands on.
export function TargetCell<T extends { to?: string; toPacket?: string }>({ row, onChange }: { row: T; onChange: (row: T) => void }) {
  const { t } = useI18n();
  const kind = targetKind(row);
  return (
    <span className="flex gap-1">
      <select
        aria-label={t("prog.form.targetKind")}
        className={cell}
        value={kind}
        onChange={(event) => onChange(withTarget(row, event.target.value as TargetKind, row[kind] ?? ""))}
      >
        {(["to", "toPacket"] as const).map((each) => (
          <option key={each} value={each}>
            {t(kindTexts[each])}
          </option>
        ))}
      </select>
      <input
        aria-label={t("prog.form.target")}
        className={cell}
        value={row[kind] ?? ""}
        onChange={(event) => onChange(withTarget(row, kind, event.target.value))}
      />
    </span>
  );
}
