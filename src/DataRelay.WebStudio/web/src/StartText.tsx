import { useI18n } from "./i18n";
import { startKey } from "./program/condition";
import type { TransactionCard } from "./transactions";

// What starts a transaction, in words: the tag as the station writes it and the
// condition on it, "= 1" or "rising edge", or how many conditions a combined
// start weighs.
export function StartText({ card }: { card: TransactionCard }) {
  const { t } = useI18n();
  const { tag, kind, value, conditions } = card.start;
  const key = startKey(kind);
  const condition = key === null ? null : t(key, { value: value ?? "" });

  if (conditions > 1 || (conditions === 1 && tag === null && condition === null)) {
    return <span className="text-text-muted">{t("tx.conditions", { count: conditions })}</span>;
  }
  if (tag === null && condition === null) {
    return <span className="text-text-dim">{t("tx.noStart")}</span>;
  }

  return (
    <span className="inline-flex flex-wrap items-baseline gap-x-1.5">
      <span className="font-mono text-text">{tag ?? "?"}</span>
      {condition && <span className="text-text-muted">{condition}</span>}
    </span>
  );
}
