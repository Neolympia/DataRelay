import { useId, useState } from "react";
import { useI18n } from "../i18n";
import { ListTitle } from "../Ledger";
import { Loading } from "../Loading";
import { Problem } from "../Problem";
import { StatusMark } from "../StatusMark";
import { addButton, hint } from "../ui";
import { DatabaseDialog } from "./DatabaseDialog";
import { DatabaseRow } from "./DatabaseRow";
import { keyWritable } from "./databases";
import { useDatabases } from "./useDatabases";

// The databases the stations' procedures run on, in a column of their own beside the
// stations: each with whether it answers, added and changed in a window. While the data
// key is locked or will not open nothing can be saved, and the head says why before
// anybody tries.
export function DatabasesPanel() {
  const { t } = useI18n();
  const id = useId();
  const { list, unreadable, standingOf, answered, changed } = useDatabases();
  const [adding, setAdding] = useState(false);
  const [opened, setOpened] = useState<string | null>(null);

  const writable = list !== null && keyWritable(list.keyState);
  // The window follows the database as read again, and goes with it.
  const database = list?.credentials.find((each) => each.name === opened) ?? null;
  const close = () => {
    setAdding(false);
    setOpened(null);
  };

  return (
    <aside aria-labelledby={id} className="space-y-4 max-xl:border-t max-xl:border-line max-xl:pt-6 xl:border-l xl:border-line xl:pl-6">
      <ListTitle id={id} title={t("databases.title")} count={list?.credentials.length ?? null} />
      {list !== null && !writable && <KeyStanding locked={list.keyState === "Locked"} />}
      {unreadable && <Problem>{t("network.notRead")}</Problem>}
      {list === null && !unreadable && <Loading>{t("page.loading")}</Loading>}
      {list !== null && (
        <>
          {list.credentials.length === 0 ? (
            <p className={hint}>{t("databases.none")}</p>
          ) : (
            <ul aria-labelledby={id} className="border-t border-line">
              {list.credentials.map((each) => (
                <DatabaseRow key={each.name} database={each} standing={standingOf(each.name)} onOpen={() => setOpened(each.name)} />
              ))}
            </ul>
          )}
          <button type="button" className={`${addButton} w-full disabled:opacity-40`} disabled={!writable} onClick={() => setAdding(true)}>
            <span aria-hidden="true" className="font-mono text-acid">
              +
            </span>
            {t("databases.add")}
          </button>
        </>
      )}

      {list !== null && (adding || database !== null) && (
        <DatabaseDialog
          key={database?.name ?? ""}
          database={database}
          standing={database === null ? undefined : standingOf(database.name)}
          providers={list.providers}
          writable={writable}
          onAnswered={answered}
          onChanged={changed}
          onClose={close}
        />
      )}
    </aside>
  );
}

// Why nothing can be saved: the key locked until an administrator unlocks it, or one
// that will not open here.
function KeyStanding({ locked }: { locked: boolean }) {
  const { t } = useI18n();

  return (
    <div className="space-y-1">
      <p className="flex items-center gap-2 font-mono text-label uppercase text-warn">
        <StatusMark shape="warn" />
        {t(locked ? "databases.keyLockedShort" : "databases.keyUnreadableShort")}
      </p>
      <p className={hint}>{t(locked ? "databases.keyLocked" : "credentials.keyUnreadable")}</p>
    </div>
  );
}
