import { useEffect, useState, type FormEvent } from "react";
import { send, type LostKey, type Refused } from "./access";
import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";
import { CodeField } from "./keyCopy/CodeField";
import { RestoreByCode, type KeyReplaced } from "./keyCopy/RestoreByCode";
import { Path, pathParts, ScreenState, ScreenTitle, screenAction, StandaloneFrame, stepHeading, stepText } from "./StandaloneFrame";
import { quietHeading, Step, StepRail } from "./StepRail";
import { Button } from "./Button";
import { useRefusal } from "./useRefusal";
import { Problem } from "./Problem";

// How often the page asks again, so it moves on by itself once DataRelay is
// restarted: to the first account after starting over, to the sign-in when
// the key was brought back.
const RetryMs = 3000;

// What DataRelay shows while its data key will not open: nothing kept can be
// read, accounts included, so nobody can sign in. It says what to try first,
// then, with the code from the data folder, which only somebody allowed to
// read that folder has, puts the key back from a key copy or, failing
// that, starts over.
export function LostKeyScreen({ lostKey, onDone }: { lostKey: LostKey; onDone: () => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [code, setCode] = useState("");
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<Refused | null>(null);
  const [outcome, setOutcome] = useState<{ said: Key; folder: string | null; notRecorded: Key | null } | null>(null);

  useEffect(() => {
    const timer = setInterval(onDone, RetryMs);
    return () => clearInterval(timer);
  }, [onDone]);

  async function startOver(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const answer = await send<KeyReplaced>("/api/lost-key/start-over", { code });
    setBusy(false);
    if (answer.ok) {
      setRefusal(null);
      setOutcome({
        said: "lostKey.setAside",
        folder: answer.data.setAsideIn,
        notRecorded: answer.data.notRecorded !== null ? "lostKey.startOverNotRecorded" : null,
      });
      onDone();
    } else {
      setRefusal(answer);
    }
  }

  const title = !lostKey.lost ? "lostKey.readyTitle" : lostKey.outOfReach ? "lostKey.outOfReachTitle" : "lostKey.title";

  return (
    <StandaloneFrame stopped={lostKey.lost}>
      <div className="space-y-4">
        <ScreenTitle>{t(title)}</ScreenTitle>
        <ScreenState shape={lostKey.lost ? "diamond" : "filled"} tone={lostKey.lost ? "text-hot" : "text-acid"}>
          {t(lostKey.lost ? "lostKey.stopped" : "lostKey.ready")}
        </ScreenState>
        <p className={stepText}>{t(!lostKey.lost ? "lostKey.restart" : lostKey.outOfReach ? "lostKey.outOfReach" : "lostKey.intro")}</p>
        {outcome && (
          <div className="space-y-2 text-small text-text-muted">
            {outcome.folder !== null && (
              <>
                <p>{t(outcome.said)}</p>
                <Path>{outcome.folder}</Path>
              </>
            )}
            {outcome.notRecorded && <Problem>{t(outcome.notRecorded)}</Problem>}
          </div>
        )}
      </div>

      {lostKey.lost && (
        <>
          <dl className="tile grid gap-x-6 gap-y-3 bg-plate p-5 font-mono text-label sm:grid-cols-[auto_1fr]">
            <dt className="uppercase text-text-dim">{t("lostKey.keyFile")}</dt>
            <dd className="text-text [overflow-wrap:anywhere]">{pathParts(lostKey.keyFile)}</dd>
            <dt className="uppercase text-text-dim">{t("lostKey.account")}</dt>
            <dd className="text-text [overflow-wrap:anywhere]">{lostKey.account}</dd>
          </dl>

          <StepRail>
            <Step lead>
              <h2 className={stepHeading}>{t("lostKey.firstTitle")}</h2>
              {lostKey.keeperUnreachable !== null ? (
                <>
                  <p className={stepText}>{t("lostKey.handOverAgain")}</p>
                  <p className="break-all font-mono text-label text-text-muted">{lostKey.keeperUnreachable}</p>
                  <Path>docs/linux-service.md</Path>
                  <Path>docs/container.md</Path>
                </>
              ) : lostKey.outOfReach ? (
                <p className={stepText}>{t("lostKey.outOfReachFirst")}</p>
              ) : (
                <p className={stepText}>{t("lostKey.tryFirst")}</p>
              )}
            </Step>

            {/* Putting a key back and starting over both keep a key under
                what protects it, so neither is offered while that is out of reach. */}
            {lostKey.keeperUnreachable === null && (
              <>
                <Step>
                  <CodeField codeFile={lostKey.codeFile} code={code} onCode={setCode} hint={t("lostKey.codeHint")} />
                </Step>
                <Step>
                  <RestoreByCode
                    restorePath="/api/lost-key/restore"
                    code={code}
                    consequence={t("lostKey.restoreConsequence")}
                    onStart={() => setRefusal(null)}
                    onDone={(result) => {
                      setOutcome({
                        said: "lostKey.oldKeyIn",
                        folder: result.setAsideIn,
                        notRecorded: result.notRecorded !== null ? "lostKey.notRecorded" : null,
                      });
                      onDone();
                    }}
                  />
                </Step>

                <Step>
                  <form onSubmit={(event) => void startOver(event)} className="max-w-[65ch] space-y-3">
                    <h2 className={quietHeading}>{t("lostKey.startOver")}</h2>
                    <p className="text-text-muted">{t("lostKey.startOverHint", { days: lostKey.keptForDays })}</p>
                    <Path>{lostKey.setAsideIn}</Path>
                    {refusal && <Problem>{explain(refusal)}</Problem>}
                    <Button type="submit" look="secondary" sign="startOver" className={screenAction} disabled={busy || code.trim() === ""}>
                      {t("lostKey.startOver")}
                    </Button>
                  </form>
                </Step>
              </>
            )}
          </StepRail>
        </>
      )}
    </StandaloneFrame>
  );
}
