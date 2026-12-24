import { useEffect, useState, type FormEvent } from "react";
import { send, type Locked, type Refused } from "./access";
import { useI18n } from "./i18n";
import { CodeField } from "./keyCopy/CodeField";
import { RestoreByCode } from "./keyCopy/RestoreByCode";
import { hasStarted, readAccessIfAnswered, shutRefusal, StartingPollMs } from "./locked/locked";
import { ScreenState, ScreenTitle, screenAction, screenFields, StandaloneFrame, stepHeading, stepText } from "./StandaloneFrame";
import { quietHeading, Step, StepRail } from "./StepRail";
import { NameField, PasswordField } from "./SignInFields";
import { Button } from "./Button";
import { useLockedBy, useRefusal } from "./useRefusal";
import { Problem } from "./Problem";

// What DataRelay shows after a start while its data key is kept under the
// administrators' passwords: nothing runs until one of them unlocks it, with
// their name and password, or the key is put back from a key copy, both with
// the code from the data folder, asked once for either. Either way the server
// stops and the studio starts on the same port, so the page then asks until
// the studio answers.
export function LockedScreen({ locked, onDone }: { locked: Locked; onDone: () => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [name, setName] = useState("");
  const [password, setPassword] = useState("");
  const [code, setCode] = useState("");
  const [refusal, setRefusal] = useState<Refused | null>(() => shutRefusal(locked.shutForSeconds));
  const [busy, setBusy] = useState(false);
  const [starting, setStarting] = useState(false);
  const shut = useLockedBy(refusal);

  useEffect(() => {
    if (!starting) {
      return;
    }
    const timer = setInterval(() => {
      void readAccessIfAnswered().then((answer) => {
        if (hasStarted(answer)) {
          onDone();
        }
      });
    }, StartingPollMs);
    return () => clearInterval(timer);
  }, [starting, onDone]);

  async function unlock(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await send("/api/unlock", { code, name, password });
    setBusy(false);
    if (outcome.ok) {
      setPassword("");
      setRefusal(null);
      setStarting(true);
      return;
    }
    setRefusal(outcome);
  }

  if (starting) {
    return (
      <StandaloneFrame>
        <div className="space-y-4">
          <ScreenTitle>{t("locked.startingTitle")}</ScreenTitle>
          <ScreenState shape="filled" tone="text-acid">
            {t("locked.startingState")}
          </ScreenState>
          <p className={stepText}>{t("locked.startingText")}</p>
        </div>
      </StandaloneFrame>
    );
  }

  // A wait that has run out says nothing more: the form is open again.
  const lapsed = refusal?.code === "unlock.shut" && !shut;
  const error = refusal === null || lapsed ? null : explain(refusal);

  // The steps in the order they are worth trying: the code both ways out need, an
  // administrator's password, and a key copy for when every password is forgotten.
  return (
    <StandaloneFrame stopped>
      <div className="space-y-4">
        <ScreenTitle>{t("locked.title")}</ScreenTitle>
        <ScreenState shape="diamond" tone="text-hot">
          {t("lostKey.stopped")}
        </ScreenState>
        <p className={stepText}>{t("locked.intro")}</p>
      </div>

      <StepRail>
        <Step lead>
          <CodeField codeFile={locked.codeLocation} code={code} onCode={setCode} hint={t("locked.codeHint")} />
        </Step>
        <Step>
          <form onSubmit={(event) => void unlock(event)} className={`${screenFields} space-y-6`}>
            <h2 className={stepHeading}>{t("locked.unlockTitle")}</h2>
            <NameField value={name} onChange={setName} />
            <PasswordField value={password} onChange={setPassword} />
            {error && <Problem>{error}</Problem>}
            <Button
              type="submit"
              disabled={busy || shut || code.trim() === "" || name === "" || password === ""}
              look="primary"
              sign="unlock"
              className={screenAction}
            >
              {t("locked.unlock")}
            </Button>
          </form>
        </Step>
        <Step>
          <div className="space-y-3">
            <h2 className={quietHeading}>{t("locked.forgotTitle")}</h2>
            <p className={stepText}>{t("locked.forgotHint")}</p>
          </div>
          <RestoreByCode
            restorePath="/api/unlock/restore"
            code={code}
            consequence={t("locked.restoreConsequence")}
            onStart={() => setRefusal(null)}
            onDone={() => setStarting(true)}
            quiet
          />
        </Step>
      </StepRail>
    </StandaloneFrame>
  );
}
