import { useState } from "react";
import type { Refused } from "./access";
import { useI18n } from "./i18n";
import { useConfirm } from "./useConfirm";
import { useRefusal } from "./useRefusal";
import { accounts, type ApiKeyInfo, type NewKey } from "./users";
import { Button } from "./Button";
import { field, fieldLabel, note } from "./ui";
import { Problem } from "./Problem";

type Props = { name: string; keys: ApiKeyInfo[]; onChange: () => void; startHere: boolean };

// A service account's keys. A new key is shown here once, above the list, with a way to
// copy it; after that only its id and purpose are ever seen again. A service account
// just made opens here, since it does nothing until it has a key.
export function ServiceKeys({ name, keys, onChange, startHere }: Props) {
  const { language, t } = useI18n();
  const explain = useRefusal();
  const [label, setLabel] = useState("");
  const [fresh, setFresh] = useState<NewKey | null>(null);
  const [copied, setCopied] = useState(false);
  const [error, setError] = useState<Refused | null>(null);
  const [ask, asking] = useConfirm();

  // Each attempt starts clean, so an old refusal never sits under a key
  // that was made or revoked since.
  async function create() {
    setError(null);
    const outcome = await accounts.createKey(name, label);
    if (outcome.ok) {
      setFresh(outcome.data);
      setCopied(false);
      setLabel("");
      onChange();
    } else {
      setError(outcome);
    }
  }

  async function revoke(id: string) {
    setError(null);
    const outcome = await accounts.revokeKey(name, id);
    if (outcome.ok) {
      onChange();
    } else {
      setError(outcome);
    }
  }

  // Copying needs a secure page; over plain HTTP from another computer the
  // text is still there to select by hand.
  async function copy(key: string) {
    try {
      await navigator.clipboard.writeText(key);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  }

  return (
    <div className="space-y-4">
      {fresh && (
        <div className={`${note} space-y-2`}>
          <p>{t("users.keyShownOnce")}</p>
          <div className="flex flex-wrap items-center gap-2">
            <code className="min-w-0 flex-1 break-all bg-plate px-2 py-1 font-mono text-label text-text select-all">{fresh.key}</code>
            <Button type="button" look="secondary" sign={copied ? "tick" : "copy"} onClick={() => void copy(fresh.key)}>
              {copied ? t("users.copied") : t("users.copy")}
            </Button>
          </div>
        </div>
      )}

      {keys.length === 0 ? (
        <p className="text-small text-text-muted">{t("users.noKeys")}</p>
      ) : (
        <ul className="border-t border-line">
          {keys.map((key) => (
            <li key={key.id} className="flex min-h-11 flex-wrap items-center gap-x-3 gap-y-1 border-b border-line py-2 text-small">
              <span className="font-mono text-label text-text">{key.id}</span>
              <span className="min-w-0 flex-1 basis-40 text-text-muted [overflow-wrap:anywhere]">{key.label}</span>
              <span className="font-mono text-label text-text-dim">{t("users.created", { date: new Date(key.created).toLocaleDateString(language) })}</span>
              <Button
                type="button"
                look="secondary"
                sign="remove"
                onClick={() =>
                  ask(
                    { title: t("users.revokeTitle"), consequence: t("users.revokeConsequence"), confirm: t("users.revoke"), sign: "remove" },
                    () => void revoke(key.id),
                  )
                }
              >
                {t("users.revoke")}
              </Button>
            </li>
          ))}
        </ul>
      )}

      <div className="flex flex-wrap items-end gap-2">
        <label className={`${fieldLabel} min-w-0 flex-1`}>
          <span>{t("users.keyLabel")}</span>
          <input className={field} value={label} maxLength={64} onChange={(e) => setLabel(e.target.value)} data-autofocus={startHere || undefined} />
        </label>
        <Button type="button" look="secondary" sign="key" onClick={() => void create()}>
          {t("users.newKey")}
        </Button>
      </div>

      {error && <Problem>{explain(error)}</Problem>}
      {asking}
    </div>
  );
}
