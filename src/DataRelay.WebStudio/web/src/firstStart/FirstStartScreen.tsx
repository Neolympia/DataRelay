import { useEffect, useState, type ReactNode } from "react";
import { AccessScreen } from "../AccessScreen";
import { useI18n } from "../i18n";
import { Path, ScreenState, ScreenTitle, StandaloneFrame, stepText } from "../StandaloneFrame";
import { NewInstallationSign, RestoreSign } from "./icons";
import { RestoreSnapshot } from "./RestoreSnapshot";

// How often the page asks again while DataRelay starts again, or its first
// account is made in a terminal, so it moves on to the sign-in by itself.
const RetryMs = 3000;

// One of the two ways out of a first start: a plate, as a station is, that
// raises under the pointer and takes the acid line when focused.
function Choice({ sign, title, text, onChoose }: { sign: ReactNode; title: string; text: string; onChoose: () => void }) {
  return (
    <button
      type="button"
      onClick={onChoose}
      className="tile group flex min-h-64 flex-col items-start gap-5 bg-(--face) p-6 text-left text-text transition-colors sm:p-8"
    >
      <span className="text-text-muted transition-colors group-hover:text-acid">{sign}</span>
      <span className="font-display text-tile-title font-bold uppercase">{title}</span>
      <span className="max-w-[40ch] text-text-muted">{text}</span>
    </button>
  );
}

// What a fresh installation shows: a new installation, which goes on to the
// first account, or a restore from the snapshot and key copy of the one it
// replaces. Once a restore is in place DataRelay stops and its service
// manager starts it again; meanwhile the page says so, and asks again until
// the sign-in answers. An installation whose accounts are missing offers
// neither: the page says where the first account is made, and asks again too.
export function FirstStartScreen({
  restarting,
  accountsMissing,
  keyPasswordsOffered,
  onDone,
}: {
  restarting: boolean;
  accountsMissing: boolean;
  keyPasswordsOffered: boolean;
  onDone: () => void;
}) {
  const { t } = useI18n();
  const [path, setPath] = useState<"choose" | "new" | "restore">("choose");
  const [restored, setRestored] = useState(false);
  const waiting = restarting || restored;

  useEffect(() => {
    if (!waiting && !accountsMissing) {
      return;
    }
    const timer = setInterval(onDone, RetryMs);
    return () => clearInterval(timer);
  }, [waiting, accountsMissing, onDone]);

  if (path === "new" && !waiting && !accountsMissing) {
    return <AccessScreen setup onDone={onDone} onBack={() => setPath("choose")} keyPasswordsOffered={keyPasswordsOffered} />;
  }

  return (
    <StandaloneFrame>
      {waiting ? (
        <div className="space-y-4">
          <ScreenTitle>{t("firstStart.restartingTitle")}</ScreenTitle>
          <ScreenState shape="half" tone="text-cyan">
            {t("firstStart.restartingState")}
          </ScreenState>
          <p className={stepText}>{t("firstStart.restartingText")}</p>
        </div>
      ) : accountsMissing ? (
        <div className="space-y-4">
          <ScreenTitle>{t("firstStart.accountsMissingTitle")}</ScreenTitle>
          <p className={stepText}>{t("access.setupAccountsMissing")}</p>
          <Path>DataRelay setup</Path>
        </div>
      ) : path === "restore" ? (
        <RestoreSnapshot onBack={() => setPath("choose")} onRestored={() => setRestored(true)} />
      ) : (
        <>
          <div className="space-y-4">
            <ScreenTitle>{t("firstStart.title")}</ScreenTitle>
            <p className={stepText}>{t("firstStart.intro")}</p>
          </div>
          <div className="grid gap-5 md:grid-cols-2">
            <Choice sign={<NewInstallationSign />} title={t("firstStart.new")} text={t("firstStart.newHint")} onChoose={() => setPath("new")} />
            <Choice sign={<RestoreSign />} title={t("firstStart.restoreTitle")} text={t("firstStart.restoreHint")} onChoose={() => setPath("restore")} />
          </div>
        </>
      )}
    </StandaloneFrame>
  );
}
