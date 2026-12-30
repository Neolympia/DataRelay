import { Cause } from "./Cause";
import { GivenName } from "./GivenName";
import type { ReactNode } from "react";
import { clock, duration } from "./format";
import { useI18n } from "./i18n";
import { ledgerCell, ledgerNumber, ledgerRow } from "./Ledger";
import { OutcomeBadge } from "./OutcomeBadge";
import { StartText } from "./StartText";
import type { TransactionCard } from "./transactions";
import { badge } from "./ui";

type Props = { card: TransactionCard; onOpen: () => void; onCompare: () => void };

// One transaction in its station's ledger: its name with what needs a look, what starts
// it and what it calls, and how its runs have gone, each fact in its column so two
// transactions compare at a glance. One click on the row opens it: its name is the
// button, stretched over the row; the badge of changes not applied is a button of its
// own above it, never one inside another.
export function TransactionRow({ card, onOpen, onCompare }: Props) {
  const { language, t } = useI18n();
  const live = card.live;
  // A figure in its column, and with its word where the row folds; a missing one is a
  // dim dash in the column and nothing at all in the folded row.
  const figure = (shown: ReactNode, folded: ReactNode = shown, extra = "") => (
    <td className={`${ledgerNumber} max-xl:order-2 ${extra} ${shown === null ? "max-xl:hidden" : ""}`}>
      {shown === null ? (
        <span className="text-text-dim">—</span>
      ) : folded === shown ? (
        shown
      ) : (
        <>
          <span className="max-xl:hidden">{shown}</span>
          <span className="xl:hidden">{folded}</span>
        </>
      )}
    </td>
  );

  return (
    <tr id={`transaction-${card.key}`} className={`${ledgerRow} scroll-mt-4`}>
      <td className={`${ledgerCell} max-xl:min-w-0 max-xl:flex-1`}>
        <div className="flex flex-wrap items-center gap-x-3 gap-y-1.5">
          <button
            type="button"
            onClick={onOpen}
            className={`min-h-8 text-left text-row font-semibold after:absolute after:inset-0 after:content-[''] finger:min-h-11 ${card.named ? "text-text" : "text-text-dim"}`}
          >
            <GivenName name={card.name} named={card.named} />
          </button>
          <span className="flex flex-wrap items-center gap-1.5 font-mono text-label">
            {card.onlineOnly && <span className={badge.fileGone}>{t("tx.onlineOnly")}</span>}
            {card.differs && !card.onlineOnly && <DiffersBadge onCompare={card.differences.length > 0 ? onCompare : null} />}
            {card.overclock !== null && (
              <span className={badge.overclock} title={t("overclock.title")}>
                {t("tile.overclock", { interval: card.overclock })}
              </span>
            )}
            {card.problems > 0 && <span className={badge.problems}>{t("tile.problems", { count: card.problems })}</span>}
          </span>
        </div>
      </td>
      <td className={`${ledgerCell} max-xl:order-1 max-xl:basis-full`}>
        <p className="flex flex-wrap items-baseline gap-x-2 text-small">
          {card.defined && (
            <>
              <StartText card={card} />
              <span className="text-text-dim">→</span>
            </>
          )}
          {card.procedures.length > 0 ? (
            <span className="font-mono text-text">{card.procedures.join(", ")}</span>
          ) : (
            <span className="text-text-dim">{t("tx.noProcedure")}</span>
          )}
          {card.defined && <span className="text-text-muted">{t("tx.blocks", { count: card.steps })}</span>}
        </p>
        {live?.lastErrorMessage && (
          <div className="mt-1">
            <Cause text={live.lastErrorMessage} on="row" />
          </div>
        )}
      </td>
      <td className={`${ledgerCell} whitespace-nowrap`}>
        {live ? <OutcomeBadge outcome={live.lastOutcome} /> : <span className="font-mono text-label uppercase text-text-dim">{t("tx.notRunning")}</span>}
      </td>
      {figure(live?.lastRunAt ? clock(live.lastRunAt, language) : null, live?.lastRunAt ? t("tx.last", { time: clock(live.lastRunAt, language) }) : null)}
      {figure(live?.lastDurationMs != null ? duration(live.lastDurationMs, language) : null)}
      {figure(live ? live.runs : null, live ? t("tx.runs", { count: live.runs }) : null)}
      {figure(live ? live.failures : null, live ? t("tile.failures", { count: live.failures }) : null, live && live.failures > 0 ? "text-hot" : "")}
    </tr>
  );
}

// A press on the badge opens the comparison and nothing else, above the row's own button.
function DiffersBadge({ onCompare }: { onCompare: (() => void) | null }) {
  const { t } = useI18n();

  if (onCompare === null) {
    return <span className={badge.differs}>{t("tile.differs")}</span>;
  }

  return (
    <button
      type="button"
      title={t("compare.open")}
      className={`${badge.differs} relative z-10 inline-flex min-h-6 items-center finger:min-h-11 underline decoration-dotted underline-offset-2 hover:bg-plate-raised`}
      onClick={onCompare}
    >
      {t("tile.differs")}
    </button>
  );
}
