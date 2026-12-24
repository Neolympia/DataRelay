import { useState } from "react";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { ReasonDialog } from "./ReasonDialog";
import { stations, type Changed, type Tile } from "./stations";
import { Button } from "./Button";

type Props = { tile: Tile; ready: boolean; onChanged: (warnings: Changed["warnings"]) => void };

// Putting a station's file online, for whoever may change what runs, with a reason for
// the audit log. Offered only where it would change something; held while the file has
// problems, which the head says beside the badges.
export function ApplyStation({ tile, ready, onChanged }: Props) {
  const { t, tn } = useI18n();
  const [asking, setAsking] = useState(false);

  return (
    <>
      <Button type="button" look="primary" sign="apply" disabled={!ready} onClick={() => setAsking(true)}>
        {t("apply.apply")}
      </Button>
      {asking && (
        <ReasonDialog
          title={tn("apply.title", { name: <GivenName name={tile.name} named={tile.named} /> })}
          consequence={t("apply.consequence")}
          confirm={t("apply.apply")}
          sign="apply"
          onConfirm={(reason) => stations.apply(tile.key, reason)}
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
