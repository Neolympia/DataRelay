import { useId, useRef } from "react";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { routeHash } from "./route";
import { attentionOf, hostOf, type Tile } from "./stations";
import { useStill } from "./motion";
import { StatusDot } from "./StatusDot";
import { TileBadges } from "./TileBadges";
import { useTileJolt } from "./tileJolt";
import { warningText } from "./warningText";

type Props = { tile: Tile };

// One station on the stations page. A station that needs somebody fills its
// tile and says why; a healthy one stays quiet. Its name is a link that covers
// the whole tile: a click, a tap or Enter opens the station, and the browser
// offers a new tab as for any link. The rest of the tile describes the link,
// so a screen reader hears the state with the name. A lit tile jolts now and
// then, unless its person keeps the page still.
export function StationTile({ tile }: Props) {
  const { t } = useI18n();
  const facts = useId();
  const host = hostOf(tile.endpoint);
  const attention = attentionOf(tile);
  const lit = attention !== null;
  const root = useRef<HTMLDivElement>(null);
  const still = useStill();
  useTileJolt(root, lit && !still);

  return (
    <div ref={root} className={`tile flex min-h-44 flex-col p-5 sm:min-h-56 ${lit ? "tile-lit" : "bg-(--face) text-text transition-colors"}`}>
      <h3 className={`line-clamp-2 font-display text-tile-title font-bold uppercase [overflow-wrap:anywhere] ${tile.named ? "" : "opacity-70"}`}>
        <a href={routeHash("stations", tile.key)} aria-describedby={facts} className="tile-link after:absolute after:inset-0 after:content-['']">
          <GivenName name={tile.name} named={tile.named} />
        </a>
      </h3>
      <div id={facts} className="contents">
        <p className={`mt-2 truncate font-mono text-label ${lit ? "" : "text-text-muted"}`}>{host ?? t("tile.noAddress")}</p>

        {attention?.cause != null && (
          <p data-garbled className="mt-3 line-clamp-4 text-body font-semibold [overflow-wrap:anywhere]">
            {attention.cause}
          </p>
        )}
        <TileBadges tile={tile} className="mt-3" />

        <div className="mt-auto flex flex-col gap-1.5 pt-4">
          <StatusDot status={tile.state} onHot={lit} />
          <p className={`flex flex-wrap gap-x-3 font-mono text-label ${lit ? "" : "text-text-muted"}`}>
            {/* The short form leaves the tile its room; the whole word is there on pointing at it, so
              what has a title stands above the link that covers the tile. TX and OC are the
              abbreviations of transaction and Overclock, never words to translate; the whole words on
              pointing are translated. */}
            <span className="relative" title={t("tile.transactions", { count: tile.transactions })}>
              <span translate="no">{t("tile.transactionsShort", { count: tile.transactions })}</span>
            </span>
            {/* Acid as a fact of its own, never pink: polling the PLC harder is a choice, not a failure. */}
            {tile.overclocked > 0 && (
              <span className={`relative ${lit ? "font-semibold" : "text-acid"}`} title={t("tile.overclocked", { count: tile.overclocked })}>
                <span translate="no">{t("tile.overclockedShort", { count: tile.overclocked })}</span>
              </span>
            )}
            {tile.failures > 0 && <span className={lit ? "font-semibold" : "text-hot"}>{t("tile.failures", { count: tile.failures })}</span>}
            {/* Working less well, not broken: said here, never a reason to light the tile. */}
            {tile.live?.status === "Connected" && tile.live.warnings.length > 0 && (
              <span className="relative" title={tile.live.warnings.map((warning) => warningText(t, warning)).join("\n")}>
                {t("tile.warnings", { count: tile.live.warnings.length })}
              </span>
            )}
          </p>
        </div>
      </div>
    </div>
  );
}
