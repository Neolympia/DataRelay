import { GivenName } from "./GivenName";
import { lazy, Suspense, useState } from "react";
import { Back } from "./Back";
import { Loading } from "./Loading";
import { useI18n } from "./i18n";
import { useOpenStation } from "./openStation";
import type { Program } from "./program/model";
import { stations } from "./stations";
import { following, type Renamed, renamedTo } from "./renaming";
import { type StationFile, within, withoutTransaction } from "./transactions";

// The transaction editor weighs more than the rest of the page together, so it is
// fetched only when somebody opens a transaction.
const TransactionProgramPage = lazy(() => import("./program/TransactionProgramPage").then((module) => ({ default: module.TransactionProgramPage })));

// One transaction of the open station, by the key of its card.
export function OpenTransaction({ transaction }: { transaction: string }) {
  const { t } = useI18n();
  const { tile, ready, detail, file, applied, cards, changes, reading, save, go } = useOpenStation();
  const [renamed, setRenamed] = useState<Renamed | null>(null);
  const follow = following(transaction, renamed, (each) => placeOf(file, each) >= 0);
  const at = renamed?.names.lastIndexOf(transaction) ?? -1;
  if (renamed !== null && follow === null) {
    setRenamed(null);
  } else if (renamed !== null && at > renamed.reached) {
    setRenamed({ ...renamed, reached: at });
  }
  const name = follow?.name ?? transaction;
  const key = follow?.key ?? transaction;
  const place = placeOf(file, name);
  // The file the transaction is changed in, when it may be and holds it.
  const editing = changes !== null && place >= 0 ? changes : null;

  // The transaction goes back into the file where it was, the rest of the
  // station untouched. A rename moves the page along with it, the editor
  // staying open until the file read again holds the new name.
  const saveProgram =
    editing &&
    (async (program: Program) => {
      const transactions = [...(editing.transactions ?? [])];
      transactions[place] = program;
      const outcome = await save({ ...editing, transactions });
      const newName = program.name?.trim();
      // Against the address, not the file, which may not be read back yet.
      if (outcome.ok && newName && newName !== transaction) {
        setRenamed(renamedTo(renamed, transaction, newName));
        go(tile.key, newName);
      }
      return outcome;
    });

  // What runs keeps the transaction until the station is applied.
  const remove =
    editing &&
    (async () => {
      const outcome = await save(withoutTransaction(editing, place));
      if (outcome.ok) {
        go(tile.key);
      }
      return outcome;
    });

  return (
    <div className="space-y-4">
      <Back label={<GivenName name={tile.name} named={tile.named} />} onBack={() => go(tile.key)} />
      {ready ? (
        <Suspense fallback={<Loading>{t("page.loading")}</Loading>}>
          <TransactionProgramPage
            key={key}
            controller={file?.controller}
            card={cards.find((card) => card.key === name) ?? null}
            raw={transactionAt(file, name) ?? transactionAt(applied, name)}
            problems={(detail?.errors ?? []).filter((error) => within(error.path, `Transactions[${place}]`))}
            warnings={(detail?.warnings ?? []).filter((warning) => within(warning.path, `Transactions[${place}]`))}
            within={`Transactions[${place}]`}
            reading={reading}
            onSave={saveProgram}
            onDelete={remove}
            readSignature={(procedure) => stations.signature(tile.key, procedure)}
          />
        </Suspense>
      ) : (
        <Loading>{t("dashboard.loading")}</Loading>
      )}
    </div>
  );
}

// A transaction's place in the file, found the way its card is keyed: by
// name, or by its place for one not yet named. -1 when the file lacks it.
function placeOf(file: StationFile | null, key: string): number {
  const transactions = file?.transactions ?? [];
  const byName = transactions.findIndex((candidate) => candidate.name?.trim() === key);
  if (byName >= 0) {
    return byName;
  }
  const place = /^#(\d+)$/.exec(key);
  const index = place ? Number(place[1]) - 1 : -1;
  return index < transactions.length ? index : -1;
}

function transactionAt(file: StationFile | null, key: string): object | null {
  return file?.transactions?.[placeOf(file, key)] ?? null;
}
