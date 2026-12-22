import { useState, type FormEvent } from "react";
import { MinPasswordLength, send, type Refused } from "./access";
import { Back } from "./Back";
import { ForgottenPassword } from "./ForgottenPassword";
import { useI18n } from "./i18n";
import { emptyPair, pairReady, PasswordPair } from "./PasswordPair";
import { FloatingField, NameField, PasswordField } from "./SignInFields";
import { ScreenTitle, screenAction, screenFields, StandaloneFrame, stepText } from "./StandaloneFrame";
import { WordmarkLarge } from "./Wordmark";
import { setupBody } from "./firstStart/setupBody";
import { caption, notice, primary } from "./ui";
import { useLockedBy, useRefusal } from "./useRefusal";
import { Problem } from "./Problem";

// The form for the first account, reached from the first start's choice,
// which onBack goes back to; after that, the sign-in. From another computer
// the first account also needs the one-time code DataRelay printed in its
// log, and the field for it appears once the server has asked for it. After
// too many wrong passwords the form stays shut and counts down to when it
// opens again.
//
// When the data key can be put under passwords, the first account's form
// asks how DataRelay starts after a restart. If that was asked and could not
// be done, the account exists anyway and a notice says so before going on.
export function AccessScreen({
  setup,
  onDone,
  onBack,
  keyPasswordsOffered = false,
}: {
  setup: boolean;
  onDone: () => void;
  onBack?: () => void;
  keyPasswordsOffered?: boolean;
}) {
  const { language, t } = useI18n();
  const explain = useRefusal();
  const [name, setName] = useState("");
  const [password, setPassword] = useState("");
  const [pair, setPair] = useState(emptyPair);
  const [code, setCode] = useState("");
  const [needsCode, setNeedsCode] = useState(false);
  const [refusal, setRefusal] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);
  const [askPassword, setAskPassword] = useState(false);
  const [keyNotPut, setKeyNotPut] = useState(false);
  const locked = useLockedBy(refusal);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = setup
      ? await send<{ keyPasswords?: boolean }>(
          "/api/access/setup",
          setupBody({ name, password: pair.password, code, language }, keyPasswordsOffered, askPassword),
        )
      : await send("/api/access/sign-in", { name, password });
    setBusy(false);

    if (outcome.ok) {
      const asked = setup && keyPasswordsOffered && askPassword;
      const data = outcome.data as { keyPasswords?: boolean } | undefined;
      if (asked && data?.keyPasswords !== true) {
        setKeyNotPut(true);
        return;
      }
      onDone();
      return;
    }

    if (setup && outcome.code === "access.setupNeedsCode") {
      setNeedsCode(true);
    }
    setRefusal(outcome);
  }

  // A lock that has run out says nothing more: the form is open again.
  const lapsed = refusal?.code === "access.lockedOut" && !locked;
  const error = refusal === null || lapsed ? null : explain(refusal);
  // A new account waits for the two passwords to match; signing in is always offered, its two
  // fields being required, so the press says what is missing rather than a button that seems dead.
  const ready = !setup || (name !== "" && pairReady(pair));

  if (keyNotPut) {
    return (
      <StandaloneFrame>
        <ScreenTitle>{t("firstStart.keyNotPutTitle")}</ScreenTitle>
        <div className={`${screenFields} space-y-6`}>
          <p className={notice}>{t("firstStart.keyNotPut")}</p>
          <button type="button" className={`${primary} ${screenAction}`} onClick={onDone}>
            {t("firstStart.keyNotPutContinue")}
          </button>
        </div>
      </StandaloneFrame>
    );
  }

  // The name drawn large on the left from the large breakpoint, the form on a cut plate beside it.
  return (
    <StandaloneFrame wide>
      <div className="grid items-center gap-10 lg:grid-cols-[1.15fr_1fr] lg:gap-16 lg:pt-10">
        <div className="hidden lg:block">
          <WordmarkLarge />
        </div>
        <div className="tile space-y-6 bg-plate p-6 [--cut:22px] sm:p-8">
          <div className="space-y-3">
            {onBack && <Back label={t("firstStart.back")} onBack={onBack} />}
            <h1 className="text-balance font-display text-page-title font-extrabold uppercase">{setup ? t("firstStart.new") : t("access.signIn")}</h1>
            {setup && <p className={stepText}>{t("access.setupIntro")}</p>}
          </div>

          <form onSubmit={(event) => void submit(event)} className="space-y-5">
            <NameField value={name} onChange={setName} />

            {setup ? (
              <div className="space-y-1.5">
                <PasswordPair value={pair} onChange={setPair} floating />
                <span className={`block ${caption}`}>{t("access.passwordHint", { min: MinPasswordLength })}</span>
              </div>
            ) : (
              <PasswordField value={password} onChange={setPassword} />
            )}

            {setup && keyPasswordsOffered && (
              <fieldset className="text-small">
                <legend className="pb-1 text-text-muted">{t("firstStart.restartChoice")}</legend>
                <label className="flex min-h-11 cursor-pointer items-start gap-3 py-2 text-text">
                  <input
                    type="radio"
                    name="restart"
                    className="mt-0.5 size-5 shrink-0 cursor-pointer accent-acid"
                    checked={!askPassword}
                    onChange={() => setAskPassword(false)}
                  />
                  <span>{t("firstStart.restartByItself")}</span>
                </label>
                <label className="flex min-h-11 cursor-pointer items-start gap-3 py-2 text-text">
                  <input
                    type="radio"
                    name="restart"
                    className="mt-0.5 size-5 shrink-0 cursor-pointer accent-acid"
                    checked={askPassword}
                    onChange={() => setAskPassword(true)}
                  />
                  <span>{t("firstStart.restartAskPassword")}</span>
                </label>
                {askPassword && <p className={caption}>{t("firstStart.restartAskPasswordHint")}</p>}
              </fieldset>
            )}

            {needsCode && (
              <div className="space-y-1.5">
                <FloatingField
                  label={t("access.code")}
                  className="font-mono uppercase tracking-wider"
                  value={code}
                  onChange={(e) => setCode(e.target.value)}
                  required
                />
                <span className={`block ${caption}`}>{t("access.codeHint")}</span>
              </div>
            )}

            {error && <Problem>{error}</Problem>}

            <button type="submit" disabled={busy || locked || !ready} className={`${primary} w-full`}>
              {setup ? t("access.createAccount") : t("access.signIn")}
            </button>
          </form>

          {!setup && <ForgottenPassword />}
        </div>
      </div>
    </StandaloneFrame>
  );
}
