import { useI18n } from "./i18n";
import { applyState, attentionOf, type Tile } from "./stations";

// One sentence on a station's file against what runs, in its head. Whether there is something
// to apply is for whoever applies; whose approval is waited for, or was given, is for
// everybody who reads the file, since whoever approves may apply nothing.
export function ApplyNote({ tile, applies }: { tile: Tile; applies: boolean }) {
  const { language, t } = useI18n();
  const lit = attentionOf(tile) !== null;
  const quiet = `text-small ${lit ? "" : "text-text-muted"}`;
  const state = applyState(tile);

  if (state === "unapproved") {
    const savedBy = tile.approval?.savedBy ?? null;
    return (
      <p className={`text-small ${lit ? "" : "text-text"}`}>
        {savedBy === null
          ? t("approval.unknown")
          : tile.approval?.byKey
            ? t("approval.byKey")
            : t("approval.waiting", { names: new Intl.ListFormat(language, { type: "disjunction" }).format(savedBy) })}
      </p>
    );
  }
  if (state === "ready" && tile.approval?.given) {
    const { by, at } = tile.approval.given;
    const when = new Intl.DateTimeFormat(language, { dateStyle: "short", timeStyle: "short" }).format(new Date(at));
    return <p className={quiet}>{t("approval.given", { name: by, when })}</p>;
  }
  if (applies && state === "applied") {
    return <p className={quiet}>{t("apply.applied")}</p>;
  }
  if (applies && state === "problems") {
    return <p className={`text-small font-semibold ${lit ? "" : "text-hot"}`}>{t("apply.problems")}</p>;
  }
  return null;
}
