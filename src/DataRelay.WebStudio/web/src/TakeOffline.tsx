import { useState } from "react";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { ReasonDialog } from "./ReasonDialog";
import { stations, type Changed } from "./stations";
import { secondary } from "./ui";

type Props = { running: string; onChanged: (warnings: Changed["warnings"]) => void };

// Taking a running station off, for whoever may change what runs: a stop, so it is
// confirmed in the danger look, with a reason for the audit log.
export function TakeOffline({ running, onChanged }: Props) {
  const { t, tn } = useI18n();
  const [asking, setAsking] = useState(false);

  return (
    <>
      <button type="button" className={secondary} onClick={() => setAsking(true)}>
        {t("offline.takeOffline")}
      </button>
      {asking && (
        <ReasonDialog
          title={tn("offline.title", { name: <GivenName name={running} named /> })}
          consequence={t("offline.consequence")}
          confirm={t("offline.takeOffline")}
          danger
          onConfirm={(reason) => stations.takeOffline(running, reason)}
          onDone={(changed) => {
            setAsking(false);
            onChanged(changed.warnings);
          }}
          onClose={() => setAsking(false)}
        />
      )}
    </>
  );
}
