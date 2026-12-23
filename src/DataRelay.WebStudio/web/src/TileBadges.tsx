import { useI18n } from "./i18n";
import { applyState, type Tile } from "./stations";
import { badge } from "./ui";

// What needs somebody's attention about a station besides its link: changes saved but not
// applied, a file somebody else has to approve, a file deleted while its station still runs,
// and problems in the file that would stop it from being applied.
export function TileBadges({ tile, className = "" }: { tile: Tile; className?: string }) {
  const { t } = useI18n();
  const problems = tile.problems > 0 && (tile.state === "NotApplied" || tile.differs || tile.unreadable);

  const unapproved = applyState(tile) === "unapproved";

  if (!tile.differs && !unapproved && !tile.fileGone && !problems) {
    return null;
  }

  return (
    <div className={`flex flex-wrap gap-1.5 font-mono text-label ${className}`}>
      {tile.differs && <span className={badge.differs}>{t("tile.differs")}</span>}
      {unapproved && <span className={badge.unapproved}>{t("tile.unapproved")}</span>}
      {tile.fileGone && <span className={badge.fileGone}>{t("tile.fileGone")}</span>}
      {problems && <span className={badge.problems}>{t("tile.problems", { count: tile.problems })}</span>}
    </div>
  );
}
