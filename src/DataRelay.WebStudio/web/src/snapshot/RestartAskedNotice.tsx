import { useEffect, useState } from "react";
import { useI18n } from "../i18n";
import { notice } from "../ui";
import { readSnapshot } from "./snapshot";

// Over every other page: a restore forgotten would replace the data folder at
// the next restart, perhaps weeks later and after a blackout. It leads to the Backup
// page, where the waiting restore is told and can be discarded.
export function RestartAskedNotice({ onOpen }: { onOpen: () => void }) {
  const { t } = useI18n();
  const [waiting, setWaiting] = useState(false);

  useEffect(() => {
    void readSnapshot().then((status) => setWaiting(status?.pending != null));
  }, []);

  return waiting ? (
    <p className={notice}>
      {t("snapshot.restartPending")}{" "}
      <button type="button" className="font-semibold underline underline-offset-2 hover:text-text" onClick={onOpen}>
        {t("snapshot.restartPendingOpen")}
      </button>
    </p>
  ) : null;
}
