import { useState } from "react";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { ReasonDialog } from "./ReasonDialog";
import { stations, type Tile } from "./stations";
import { Button } from "./Button";

type Props = { tile: Tile; onDeleted: () => void };

// Deleting a station's file, for whoever may change the files. The file is
// gone for good, so it asks why, as a change to what runs does; what runs
// from it is left alone until somebody takes it offline.
export function DeleteStation({ tile, onDeleted }: Props) {
  const { t, tn } = useI18n();
  const [asking, setAsking] = useState(false);

  return (
    <>
      <Button type="button" look="secondary" sign="remove" onClick={() => setAsking(true)}>
        {t("station.delete")}
      </Button>
      {asking && (
        <ReasonDialog
          title={tn("station.deleteTitle", { name: <GivenName name={tile.name} named={tile.named} /> })}
          consequence={t(tile.live ? "station.deleteRunning" : "station.deleteConsequence")}
          confirm={t("station.delete")}
          sign="remove"
          danger
          onConfirm={(reason) => stations.remove(tile.key, reason)}
          onDone={onDeleted}
          onClose={() => setAsking(false)}
        />
      )}
    </>
  );
}
