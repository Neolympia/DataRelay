import { useEffect, useState, type FormEvent } from "react";
import { send, type Refused } from "../access";
import { useI18n } from "../i18n";
import { Modal } from "../Modal";
import { PlateCell } from "../PlateCell";
import { Button } from "../Button";
import { caption, field, fieldLabel, hint, windowFrame, windowNarrow, windowTitle } from "../ui";
import { useLockedBy, useRefusal } from "../useRefusal";
import { readKeyPasswords, type KeyPasswordsStatus } from "./keyPasswords";
import { Problem } from "../Problem";

// Whether the data key is kept under the administrators' passwords, a cell of the backup's
// tile beside the key copy it can be recovered with. Changing it is rare and weighs on
// every restart, so it is a secondary button, and asks for the signed-in administrator's
// own password, once: it is an existing one, not a new one.
export function KeyPasswordsCell() {
  const { t } = useI18n();
  const explain = useRefusal();
  const [status, setStatus] = useState<KeyPasswordsStatus | null>(null);
  const [unreadable, setUnreadable] = useState(false);
  const [asking, setAsking] = useState(false);
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);
  const waiting = useLockedBy(error);

  useEffect(() => {
    void readKeyPasswords().then((next) => {
      setStatus(next);
      setUnreadable(next === null);
    });
  }, []);

  if (status === null) {
    return unreadable ? (
      <PlateCell label={t("keyPasswords.title")} shape="diamond" colour="text-hot" word={t("backup.notRead")}>
        <Problem>{t("network.notRead")}</Problem>
      </PlateCell>
    ) : null;
  }

  function close() {
    setAsking(false);
    setPassword("");
    setError(null);
  }

  async function change(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await send(status?.on ? "/api/key-passwords/off" : "/api/key-passwords/on", { password });
    setBusy(false);
    if (!outcome.ok) {
      setError(outcome);
      return;
    }
    close();
    const next = await readKeyPasswords();
    setStatus(next);
    setUnreadable(next === null);
  }

  const on = status.on;
  const canChange = status.changeableHere;
  // A wait that has run out says nothing more: the form is open again.
  const lapsed = error?.code === "access.lockedOut" && !waiting;

  return (
    <PlateCell
      label={t("keyPasswords.title")}
      shape={on ? "filled" : "hollow"}
      colour={on ? "text-acid" : "text-text-dim"}
      word={t(on ? "backup.on" : "backup.off")}
      action={
        <Button type="button" look="secondary" sign={on ? "switchOff" : "switchOn"} disabled={!canChange} onClick={() => setAsking(true)}>
          {t(on ? "keyPasswords.turnOff" : "keyPasswords.turnOn")}
        </Button>
      }
    >
      <p className="text-small text-text">{t(on ? "keyPasswords.stateOn" : "keyPasswords.stateOff")}</p>
      <p className={hint}>{t("keyPasswords.intro")}</p>
      {!canChange && <p className={caption}>{t("keyPasswords.thisComputerOnly")}</p>}

      {asking && (
        <Modal onClose={close} labelledBy="key-passwords-title" onSubmit={(event) => void change(event)} className={`${windowNarrow} space-y-4 ${windowFrame}`}>
          <h2 id="key-passwords-title" className={windowTitle}>
            {t(on ? "keyPasswords.turnOffTitle" : "keyPasswords.turnOnTitle")}
          </h2>
          <p className={hint}>{t(on ? "keyPasswords.turnOffConsequence" : "keyPasswords.turnOnConsequence")}</p>
          <label className={fieldLabel}>
            <span>{t("keyPasswords.ownPassword")}</span>
            <input
              className={field}
              type="password"
              autoComplete="current-password"
              data-autofocus
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </label>
          {error && !lapsed && <Problem>{explain(error)}</Problem>}
          <div className="flex justify-end gap-2">
            <Button type="button" look="secondary" sign="close" onClick={close}>
              {t("stations.cancel")}
            </Button>
            <Button type="submit" look="primary" sign={on ? "switchOff" : "switchOn"} disabled={busy || waiting || password === ""}>
              {t(on ? "keyPasswords.turnOff" : "keyPasswords.turnOn")}
            </Button>
          </div>
        </Modal>
      )}
    </PlateCell>
  );
}
