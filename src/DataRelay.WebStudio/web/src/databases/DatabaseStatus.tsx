import { useI18n } from "../i18n";
import { StatusMark } from "../StatusMark";
import { hint } from "../ui";
import type { lookOf } from "./databases";

type Look = ReturnType<typeof lookOf>;

// How a database stands: its mark and its word, in mono capitals.
export function DatabaseStatus({ look }: { look: Look }) {
  const { t } = useI18n();
  return (
    <span className={`inline-flex items-center gap-2 font-mono text-label uppercase ${look.word}`}>
      <StatusMark shape={look.shape} className={look.mark} />
      {t(look.text)}
    </span>
  );
}

// The same with what to do about it, and the driver's message, which names the server's
// own reason: in English or the server's language, as it came.
export function DatabaseStatusInFull({ look, detail }: { look: Look; detail: string | null }) {
  const { t } = useI18n();
  return (
    <div className="space-y-2">
      <DatabaseStatus look={look} />
      {look.hint !== null && <p className={`max-w-[65ch] ${hint}`}>{t(look.hint)}</p>}
      {detail !== null && (
        <p translate="no" className="max-w-[65ch] font-mono text-label text-text-dim [overflow-wrap:anywhere]">
          {detail}
        </p>
      )}
    </div>
  );
}
