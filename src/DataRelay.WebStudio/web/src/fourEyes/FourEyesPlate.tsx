import { useEffect, useState, type FormEvent, type ReactNode } from "react";
import type { Refused } from "../access";
import { ConfirmDialog } from "../ConfirmDialog";
import { useI18n } from "../i18n";
import { PlateCell } from "../PlateCell";
import { Problem } from "../Problem";
import { Button } from "../Button";
import { caption, hint } from "../ui";
import type { Account } from "../users";
import { useRefusal } from "../useRefusal";
import { readFourEyes, setFourEyes, type FourEyesView } from "./fourEyes";

// Accounts are the ones listed under the plate: read again, they may change who approves.
type Props = { accounts: Account[]; changes: boolean };

// Whether a station's change takes two people, on the page that says who they are. With
// fewer than two people who can approve it says so, on or off: whoever of them saves has
// nobody to ask. Only an owner changes it.
export function FourEyesPlate({ accounts, changes }: Props) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [view, setView] = useState<FourEyesView | "reading" | "failed">("reading");
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);

  useEffect(() => {
    let cancelled = false;
    void readFourEyes().then((next) => {
      if (!cancelled) {
        setView(next ?? "failed");
      }
    });
    return () => {
      cancelled = true;
    };
  }, [accounts]);

  if (view === "reading") {
    return null;
  }
  if (view === "failed") {
    return (
      <Plate>
        <PlateCell label={t("fourEyes.title")} shape="diamond" colour="text-hot" word={t("backup.notRead")}>
          <Problem>{t("network.notRead")}</Problem>
        </PlateCell>
      </Plate>
    );
  }

  const { on, approvers } = view;
  const few = approvers < 2;

  async function change(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await setFourEyes(!on);
    setBusy(false);
    setAsking(false);
    setError(outcome.ok ? null : outcome);
    if (outcome.ok) {
      setView(outcome.data);
    }
  }

  return (
    <Plate>
      <PlateCell
        label={t("fourEyes.title")}
        shape={!on ? "hollow" : few ? "warn" : "filled"}
        colour={!on ? "text-text-dim" : few ? "text-warn" : "text-acid"}
        word={t(on ? "backup.on" : "backup.off")}
        action={
          changes && (
            <Button type="button" look="secondary" sign={on ? "switchOff" : "switchOn"} onClick={() => setAsking(true)}>
              {t(on ? "fourEyes.turnOff" : "fourEyes.turnOn")}
            </Button>
          )
        }
      >
        <p className="text-small text-text">{t(on ? "fourEyes.stateOn" : "fourEyes.stateOff")}</p>
        <p className={hint}>{t("fourEyes.intro")}</p>
        <p className={few ? "text-small text-warn" : hint}>
          {t("fourEyes.approvers", { count: approvers })}
          {few && ` ${t("fourEyes.few")}`}
        </p>
        {!changes && <p className={caption}>{t("fourEyes.ownersOnly")}</p>}
        {error && <Problem>{explain(error)}</Problem>}
      </PlateCell>
      {asking && (
        <ConfirmDialog
          id="four-eyes-title"
          title={t(on ? "fourEyes.turnOffTitle" : "fourEyes.turnOnTitle")}
          consequence={t(on ? "fourEyes.turnOffConsequence" : "fourEyes.turnOnConsequence")}
          confirm={t(on ? "fourEyes.turnOff" : "fourEyes.turnOn")}
          sign={on ? "switchOff" : "switchOn"}
          busy={busy}
          danger={on}
          onClose={() => setAsking(false)}
          onConfirm={(event) => void change(event)}
        />
      )}
    </Plate>
  );
}

function Plate({ children }: { children: ReactNode }) {
  return <section className="tile tile-head bg-(--face) p-4 sm:p-6">{children}</section>;
}
