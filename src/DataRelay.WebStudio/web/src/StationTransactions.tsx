import { useState, type ReactNode } from "react";
import { ApplyNote } from "./ApplyNote";
import { ApplyStation } from "./ApplyStation";
import { ApproveStation } from "./ApproveStation";
import { CompareDialog } from "./CompareDialog";
import { DeleteStation } from "./DeleteStation";
import { FindingList } from "./FindingList";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { Ledger } from "./Ledger";
import { NewTransactionDialog } from "./NewTransactionDialog";
import { useOpenStation } from "./openStation";
import { RetryStation } from "./RetryStation";
import { settings, versions } from "./route";
import { SaveAgain } from "./SaveAgain";
import { Loading } from "./Loading";
import { StationHeader } from "./StationHeader";
import { applyState, attentionOf, type Difference, isUnreadable } from "./stations";
import { TakeOffline } from "./TakeOffline";
import { withTransaction } from "./transactions";
import { TransactionRow } from "./TransactionRow";
import { Button } from "./Button";
import { hint, notice } from "./ui";

// The open station: its head, with one primary action at a time, and its transactions
// in a ledger across the page's width.
export function StationTransactions() {
  const { t, tn } = useI18n();
  const {
    tile,
    readsFiles,
    ready,
    detail,
    file,
    differences,
    comparedStamp,
    cards,
    changes,
    editable,
    applies,
    approves,
    me,
    operates,
    stationWarnings,
    changeWarnings,
    setChangeWarnings,
    save,
    changed,
    listChanged,
    go,
  } = useOpenStation();
  const [adding, setAdding] = useState(false);
  const [comparing, setComparing] = useState<{ title: ReactNode; differences: Difference[] } | null>(null);
  // A file that will not open shows nothing else about itself, and deleting it
  // is the only thing left to do with it: its settings cannot be shown.
  const unreadable = (detail?.errors ?? []).filter(isUnreadable);

  // A file that is what runs has nothing to apply: that is a state, said in the
  // head, not a button held off. Applying comes first where there is something
  // to apply; trying the PLC again is the primary action only when it is not. A
  // file waiting for an approval offers that instead, to whoever may give it
  // and did not save it; one nobody is known to have saved, or a key saved, has
  // first to be saved again by a person.
  const state = applyState(tile);
  const offersApply = applies && (state === "ready" || state === "problems");
  const savedBy = tile.approval?.savedBy ?? null;
  const unanswered = savedBy === null || tile.approval?.byKey === true;
  const offersApproval = state === "unapproved" && approves && !unanswered && !savedBy.includes(me);
  const savedAgain = state === "unapproved" && unanswered ? changes : null;
  const waiting = operates && tile.live !== null && tile.live.status !== "Connected" ? tile.live.name : null;
  const lit = attentionOf(tile) !== null;
  const running = applies ? (tile.live?.name ?? null) : null;
  const afterChange = (warnings: typeof changeWarnings) => {
    setChangeWarnings(warnings);
    changed();
  };

  const actions = (
    <>
      {readsFiles && file !== null && (
        <Button type="button" look="secondary" sign="settings" onClick={() => go(tile.key, settings)}>
          {t("settings.open")}
        </Button>
      )}
      {/* Offered for a file that will not open too: going back to a version needs none. */}
      {readsFiles && (
        <Button type="button" look="secondary" sign="versions" onClick={() => go(tile.key, versions)}>
          {t("versions.title")}
        </Button>
      )}
      {/* An approval opens on the same comparison. */}
      {differences.length > 0 && !offersApproval && (
        <Button
          type="button"
          look="secondary"
          sign="compare"
          onClick={() => setComparing({ title: tn("compare.title", { name: <GivenName name={tile.name} named={tile.named} /> }), differences })}
        >
          {t("compare.compare")}
        </Button>
      )}
      {waiting !== null && <RetryStation name={waiting} look={offersApply || offersApproval || savedAgain ? "secondary" : "primary"} />}
      {offersApply && <ApplyStation tile={tile} ready={state === "ready"} stamp={comparedStamp} onChanged={afterChange} onStale={changed} />}
      {offersApproval && (
        <ApproveStation tile={tile} compared={comparedStamp === null ? null : { differences, stamp: comparedStamp, station: file }} onChanged={changed} />
      )}
      {savedAgain && <SaveAgain onSave={() => save(savedAgain)} />}
      {editable && unreadable.length > 0 && (
        <DeleteStation
          tile={tile}
          onDeleted={() => {
            listChanged();
            go(null);
          }}
        />
      )}
    </>
  );
  // A stop stands apart from the actions that build; on a phone, last and behind a rule.
  const apart = running !== null && (
    <div className={`flex flex-col max-sm:border-t max-sm:pt-3 ${lit ? "border-on-bright" : "border-line"}`}>
      <TakeOffline running={running} onChanged={afterChange} />
    </div>
  );

  return (
    <StationHeader
      tile={tile}
      note={<ApplyNote tile={tile} applies={applies} />}
      actions={actions}
      apart={apart}
      intro={tile.state === "NotApplied" && ready ? t("stations.notApplied") : undefined}
      onBack={() => go(null)}
    >
      {unreadable.length > 0 && <FindingList className={notice} heading={t("stations.unreadable")} items={unreadable} />}
      {changeWarnings.length > 0 && (
        <div className="relative">
          <FindingList
            className={notice}
            heading={t("change.warnings", { count: changeWarnings.length })}
            items={changeWarnings}
            base={{ path: "", node: file }}
          />
          <button
            type="button"
            aria-label={t("change.dismiss")}
            className="absolute right-0 top-0 grid size-11 place-items-center text-warn hover:text-text"
            onClick={() => setChangeWarnings([])}
          >
            ×
          </button>
        </div>
      )}
      {stationWarnings.length > 0 && (
        <FindingList
          className={notice}
          heading={t("stations.warnings", { count: stationWarnings.length })}
          items={stationWarnings}
          base={{ path: "", node: file }}
        />
      )}
      {!ready ? (
        <Loading>{t("dashboard.loading")}</Loading>
      ) : (
        <div className="space-y-2">
          {cards.length > 0 ? (
            <Ledger
              title={t("tx.title")}
              count={cards.length}
              heads={[
                { label: t("tx.head.name") },
                { label: t("tx.head.flow"), wide: true },
                { label: t("tx.head.outcome") },
                { label: t("tx.head.last"), numeric: true },
                { label: t("tx.head.duration"), numeric: true },
                { label: t("tx.head.runs"), numeric: true },
                { label: t("tx.head.failed"), numeric: true },
              ]}
            >
              {cards.map((card) => (
                <TransactionRow
                  key={card.key}
                  card={card}
                  onOpen={() => go(tile.key, card.key)}
                  onCompare={() =>
                    setComparing({ title: tn("compare.title", { name: <GivenName name={card.name} named={card.named} /> }), differences: card.differences })
                  }
                />
              ))}
            </Ledger>
          ) : (
            tile.state !== "NotApplied" && <p className={hint}>{t("tx.none")}</p>
          )}
          {changes && <AddTransactionRow onAdd={() => setAdding(true)} />}
        </div>
      )}
      {comparing && <CompareDialog title={comparing.title} differences={comparing.differences} station={file} onClose={() => setComparing(null)} />}
      {adding && changes && (
        <NewTransactionDialog
          file={changes}
          onCreate={(name) => save(withTransaction(changes, name))}
          onCreated={(name) => {
            setAdding(false);
            go(tile.key, name);
          }}
          onClose={() => setAdding(false)}
        />
      )}
    </StationHeader>
  );
}

// Last under the transactions, a row of the ledger drawn fainter than one, like the
// tile that adds a station.
function AddTransactionRow({ onAdd }: { onAdd: () => void }) {
  const { t } = useI18n();

  return (
    <button
      type="button"
      onClick={onAdd}
      className="flex min-h-11 w-full items-center gap-3 border border-dashed border-line px-3 text-text-muted transition-colors hover:border-acid hover:text-acid"
    >
      <span className="text-block-title font-extralight">+</span>
      <span className="text-small font-medium">{t("tx.add")}</span>
    </button>
  );
}
