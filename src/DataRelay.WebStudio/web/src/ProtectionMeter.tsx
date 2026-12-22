import type { ProtectionLevel } from "./catalog";
import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";

export const protectionTexts: Record<ProtectionLevel, Key> = {
  Standard: "protection.standard",
  High: "protection.high",
  Highest: "protection.highest",
};

const lit: Record<ProtectionLevel, number> = { Standard: 1, High: 2, Highest: 3 };

// How well a choice protects the PLC's link: three bars, as many lit as its
// level, and the level in words, which is what a screen reader says.
export function ProtectionMeter({ level }: { level: ProtectionLevel }) {
  const { t } = useI18n();
  return (
    <span className="inline-flex items-center gap-2">
      <span className="flex items-end gap-0.5" aria-hidden="true">
        {[1, 2, 3].map((bar) => (
          <span key={bar} className={`w-1 ${bar <= lit[level] ? "bg-acid" : "bg-plate"}`} style={{ height: `${4 + bar * 3}px` }} />
        ))}
      </span>
      <span className="min-w-[8ch] font-mono text-label uppercase text-text-muted">{t(protectionTexts[level])}</span>
    </span>
  );
}
