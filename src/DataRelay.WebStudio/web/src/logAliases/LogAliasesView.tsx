import { useState, type FormEvent, type ReactNode } from "react";
import type { Refused } from "../access";
import { FormSection } from "../FormSection";
import { useI18n } from "../i18n";
import { PageFrame } from "../PageFrame";
import { ScrollBox } from "../ScrollBox";
import { StatusMark } from "../StatusMark";
import { Button } from "../Button";
import { field, fieldLabel, hint } from "../ui";
import { useRefusal } from "../useRefusal";
import { translateLogs, type Translated } from "./logAliases";
import { Problem } from "../Problem";

// Process logs pasted from the journal or the event log, read back with each
// alias's value beside it. The server records every translation that tells
// an alias back, so the page says so before anything is sent. A result goes
// as soon as the text changes, and the text cannot change while it is being
// translated, so a result never stands beside lines it was not made from.
export function LogAliasesView({ children }: { children?: ReactNode }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<Translated | null>(null);
  const [error, setError] = useState<Refused | null>(null);
  const [copied, setCopied] = useState(false);

  async function translate(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await translateLogs(text);
    setBusy(false);
    setCopied(false);
    if (!outcome.ok) {
      setError(outcome);
      setResult(null);
      return;
    }
    setError(null);
    setResult(outcome.data);
  }

  // Copying needs a secure page; over plain HTTP from another computer the
  // text is still there to select by hand.
  async function copy(translated: string) {
    try {
      await navigator.clipboard.writeText(translated);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  }

  return (
    <PageFrame title={t("nav.logAliases")} intro={t("logAliases.intro")}>
      {children}
      <form onSubmit={(event) => void translate(event)} className="space-y-4">
        <label className={fieldLabel}>
          <span>{t("logAliases.textLabel")}</span>
          <textarea
            // Grows with what is pasted, so a hundred lines are seen before they are sent.
            className={`${field} field-sizing-content min-h-48 max-h-96 font-mono text-label`}
            value={text}
            onChange={(e) => {
              setText(e.target.value);
              setResult(null);
            }}
            spellCheck={false}
            readOnly={busy}
            placeholder="alias-3f9a12c0"
          />
        </label>
        {/* The warning stands beside the one button it is about. */}
        <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
          <Button type="submit" look="primary" sign="reveal" disabled={busy || text.trim() === ""}>
            {busy ? t("logAliases.translating") : t("logAliases.translate")}
          </Button>
          <p className={hint}>{t("logAliases.recorded")}</p>
        </div>
        {error && <Problem>{explain(error)}</Problem>}
      </form>

      {result !== null && (
        <FormSection title={t("logAliases.result")} wide>
          {/* How many aliases were told back is the result's fact; a thousand pasted lines
              scroll in their box rather than becoming the page. */}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p className={`flex items-center gap-2 font-mono text-label ${result.toldBack > 0 ? "text-acid" : "text-text-muted"}`}>
              <StatusMark shape={result.toldBack > 0 ? "filled" : "hollow"} className={result.toldBack > 0 ? "" : "text-text-dim"} />
              {result.toldBack > 0 ? t("logAliases.toldBack", { count: result.toldBack }) : t("logAliases.noneToldBack")}
            </p>
            <Button type="button" look="secondary" sign={copied ? "tick" : "copy"} onClick={() => void copy(result.text)}>
              {copied ? t("logAliases.copied") : t("logAliases.copy")}
            </Button>
          </div>
          <ScrollBox className="max-h-[60vh] border border-line bg-plate p-4">
            <pre className="whitespace-pre-wrap font-mono text-label text-text [overflow-wrap:anywhere]">{result.text}</pre>
          </ScrollBox>
        </FormSection>
      )}
    </PageFrame>
  );
}
