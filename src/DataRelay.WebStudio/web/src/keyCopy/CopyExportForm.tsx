import { useId, useState, type FormEvent, type ReactNode } from "react";
import type { Outcome, Refused } from "../access";
import { useI18n } from "../i18n";
import { emptyPair, PasswordPair, pairReady } from "../PasswordPair";
import { FormSection } from "../FormSection";
import { note, primary } from "../ui";
import { useRefusal } from "../useRefusal";
import type { Download } from "./keyCopy";
import { copyPasswordLimits, copyPasswordProblems, type PasswordProblem, passwordRuleTexts } from "./copyPassword";
import { Problem } from "../Problem";

// The rules always listed, so the person sees what is asked before typing, and said to
// a screen reader with the password's field; tooLong and malformed show only once
// broken, being what nobody types by chance.
const listedRules: readonly PasswordProblem[] = ["tooShort", "noUppercase", "noLowercase", "noDigit", "noOther", "repeated", "common", "contextWord"];

// Downloads a file made under a password chosen here, the same for both kinds
// of copy. The password is judged here by the server's own rules as it is
// typed, so it is never sent before it can pass; the server judges it again.
// Where it is optional, both fields left empty send none.
export function CopyExportForm({
  title,
  hint,
  before,
  busyLabel,
  saved,
  context,
  computer,
  run,
  onDone,
  passwordOptional = false,
}: {
  title: string;
  hint: string;
  // What the page says about this copy before its fields, such as when the last was made.
  before?: ReactNode;
  busyLabel: string;
  saved: (file: string) => string;
  context: string[];
  computer: string;
  run: (password: string) => Promise<Outcome<Download>>;
  onDone: () => void;
  passwordOptional?: boolean;
}) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [pair, setPair] = useState(emptyPair);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);
  const [savedFile, setSavedFile] = useState<string | null>(null);
  const rulesId = useId();

  const problems = copyPasswordProblems(pair.password, context);
  const shown = [...problems.filter((each) => !listedRules.includes(each)), ...listedRules];
  const none = passwordOptional && pair.password === "" && pair.repeat === "";
  const ready = none || (problems.length === 0 && pairReady(pair));

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setSavedFile(null);
    const outcome = await run(pair.password);
    setBusy(false);
    if (!outcome.ok) {
      setError(outcome);
      return;
    }

    const link = document.createElement("a");
    link.href = URL.createObjectURL(outcome.data.file);
    link.download = outcome.data.name;
    link.click();
    URL.revokeObjectURL(link.href);
    setPair(emptyPair);
    setError(null);
    setSavedFile(outcome.data.name);
    onDone();
  }

  return (
    <FormSection title={title} intro={hint} onSubmit={(event) => void submit(event)}>
      {before}
      <PasswordPair value={pair} onChange={setPair} describedBy={rulesId} />
      {/* One run of short items under the fields rather than a line each: read before typing,
          without pushing the button off the screen. */}
      <ul id={rulesId} className="flex flex-wrap gap-x-4 gap-y-1 text-label" aria-label={t("copyPassword.rules")}>
        {shown.map((rule) => {
          const met = !problems.includes(rule);
          return (
            <li key={rule} className={met ? "text-acid" : "text-text-muted"}>
              {met ? "✓" : "✗"} {t(passwordRuleTexts[rule], { ...copyPasswordLimits, computer })}
            </li>
          );
        })}
      </ul>
      <button type="submit" className={primary} disabled={busy || !ready}>
        {busy ? busyLabel : title}
      </button>
      {error && <Problem>{explain(error)}</Problem>}
      {savedFile && <p className={note}>{saved(savedFile)}</p>}
    </FormSection>
  );
}
