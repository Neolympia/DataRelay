import { useState } from "react";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { ReasonDialog } from "./ReasonDialog";
import { stations, type Changed, type Tile } from "./stations";
import { Button } from "./Button";

// Stamp is the compared file's, null until the comparison has been read.
type Props = {
  tile: Tile;
  ready: boolean;
  stamp: string | null;
  onChanged: (warnings: Changed["warnings"]) => void;
  // The file is no longer the one compared, so the page has to read it again.
  onStale: () => void;
};

// Putting a station's file online, for whoever may change what runs, with a reason for
// the audit log. Offered only where it would change something; held while the file has
// problems, which the head says beside the badges. What the page showed as the window
// opened is what is applied: the studio refuses it if the file has been saved since.
export function ApplyStation({ tile, ready, stamp, onChanged, onStale }: Props) {
  const { t, tn } = useI18n();
  const [looked, setLooked] = useState<string | null>(null);

  async function apply(seen: string, reason: string) {
    const outcome = await stations.apply(tile.key, seen, reason);
    if (!outcome.ok && outcome.status === 409) {
      onStale();
    }
    return outcome;
  }

  return (
    <>
      <Button type="button" look="primary" sign="apply" disabled={!ready || stamp === null} onClick={() => setLooked(stamp)}>
        {t("apply.apply")}
      </Button>
      {looked !== null && (
        <ReasonDialog
          title={tn("apply.title", { name: <GivenName name={tile.name} named={tile.named} /> })}
          consequence={t("apply.consequence")}
          confirm={t("apply.apply")}
          sign="apply"
          onConfirm={(reason) => apply(looked, reason)}
          onDone={(changed) => {
            setLooked(null);
            onChanged(changed.warnings);
          }}
          onClose={() => setLooked(null)}
        />
      )}
    </>
  );
}
