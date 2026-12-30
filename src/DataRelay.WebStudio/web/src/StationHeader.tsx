import { GivenName } from "./GivenName";
import type { ReactNode } from "react";
import { Cause } from "./Cause";
import { since } from "./format";
import { useI18n } from "./i18n";
import { PageFrame } from "./PageFrame";
import { attentionOf, type Tile } from "./stations";
import { StatusDot } from "./StatusDot";
import { StatusMark } from "./StatusMark";
import { TileBadges } from "./TileBadges";
import { warningText } from "./warningText";

type Props = {
  tile: Tile;
  // A sentence on the file against what runs, said beside the badges.
  note?: ReactNode;
  actions?: ReactNode;
  apart?: ReactNode;
  intro?: string;
  onBack: () => void;
  children: ReactNode;
};

// Which station this is, where its PLC is and how the link stands, with what may be
// done to it. A station that needs somebody lights its head as it lights its tile, by
// the same rule, and says why in a block of its own.
export function StationHeader({ tile, note, actions, apart, intro, onBack, children }: Props) {
  const { language, t } = useI18n();
  const attention = attentionOf(tile);
  const lit = attention !== null;
  const quiet = lit ? "" : "text-text-muted";
  const cause = attention?.cause ?? null;
  const warnings = tile.live?.status === "Connected" ? tile.live.warnings : [];

  return (
    <PageFrame
      title={<GivenName name={tile.name} named={tile.named} />}
      unnamed={!tile.named}
      back={{ label: t("nav.stations"), onBack }}
      tone={lit ? "lit" : "tile"}
      intro={intro}
      actions={actions}
      apart={apart}
      status={
        <div className="space-y-2">
          <p className={`break-all font-mono text-label ${tile.endpoint ? quiet : "text-text-dim"}`}>{tile.endpoint || t("tile.noAddress")}</p>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
            <StatusDot status={tile.state} onHot={lit} />
            {tile.live && <span className={`text-label ${quiet}`}>{t("station.since", { duration: since(tile.live.since, language) })}</span>}
          </div>
          {/* On a row of their own, or they would move at every second the time beside the status counts. */}
          <TileBadges tile={tile} />
          {/* The file against what runs, a fact apart from how the link stands. */}
          {note}
        </div>
      }
      below={
        cause !== null || warnings.length > 0 ? (
          <>
            {cause !== null && <Cause text={cause} on="head" />}
            {warnings.map((warning) => (
              // A warning, not a failure: the hollow square, and no colour of its own.
              <p key={warning.code} className={`flex gap-2 text-label ${lit ? "" : "text-text"}`}>
                <StatusMark shape="hollow" className="mt-0.5" />
                {warningText(t, warning)}
              </p>
            ))}
          </>
        ) : undefined
      }
    >
      {children}
    </PageFrame>
  );
}
