import { useState } from "react";
import type { Refused } from "./access";
import { ChangeRefusal } from "./ChangeRefusal";
import { CompareDialog } from "./CompareDialog";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { stations, type Difference, type Tile } from "./stations";
import { Button } from "./Button";

type Compared = { differences: Difference[]; stamp: string; station: unknown };

// Compared is null until the comparison has been read.
type Props = { tile: Tile; compared: Compared | null; onChanged: () => void };

// A second person's approval of a saved file, given in the window that shows what the
// file would change. What the window opened on is what is approved, whatever is saved or
// read again behind it: the studio refuses it if the file is no longer that one.
export function ApproveStation({ tile, compared, onChanged }: Props) {
  const { t, tn } = useI18n();
  const [looked, setLooked] = useState<Compared | null>(null);
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function approve(stamp: string) {
    setBusy(true);
    const outcome = await stations.approve(tile.key, stamp);
    setBusy(false);
    if (outcome.ok) {
      setLooked(null);
    } else {
      setRefused(outcome);
    }
    // After a refusal too, so the window opened again shows the file as it is now.
    onChanged();
  }

  return (
    <>
      <Button
        type="button"
        look="primary"
        sign="review"
        disabled={compared === null}
        onClick={() => {
          setRefused(null);
          setLooked(compared);
        }}
      >
        {t("approval.review")}
      </Button>
      {looked && (
        <CompareDialog
          title={tn("compare.title", { name: <GivenName name={tile.name} named={tile.named} /> })}
          differences={looked.differences}
          station={looked.station}
          answer={
            <Button type="button" look="primary" sign="tick" disabled={busy || refused !== null} onClick={() => void approve(looked.stamp)}>
              {t("approval.approve")}
            </Button>
          }
          refusal={refused && <ChangeRefusal refused={refused} />}
          onClose={() => setLooked(null)}
        />
      )}
    </>
  );
}
