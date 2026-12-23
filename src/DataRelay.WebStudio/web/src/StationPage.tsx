import { useMemo, useState } from "react";
import { useI18n } from "./i18n";
import { Loading } from "./Loading";
import { OpenSettings } from "./OpenSettings";
import { type OpenStation, OpenStationContext } from "./openStation";
import { OpenTransaction } from "./OpenTransaction";
import { PageFrame } from "./PageFrame";
import { PiecesContext, useStationPieces } from "./program/pieces";
import { settings, versions, type Inside } from "./route";
import type { Changed, Tile } from "./stations";
import { StationTransactions } from "./StationTransactions";
import { parseStation, transactionCards, within } from "./transactions";
import { hint } from "./ui";
import { useStationRead } from "./useStationRead";
import { OpenVersions } from "./versions/OpenVersions";

type Props = {
  station: string;
  tile: Tile | null;
  loaded: boolean;
  readsFiles: boolean;
  editable: boolean;
  applies: boolean;
  approves: boolean;
  me: string;
  operates: boolean;
  revision: string | undefined;
  inside: Inside;
  go: (station: string | null, inside?: Inside) => void;
  onChanged: () => void;
};

// Inside one station: its transactions, one of them, its settings or its versions, each
// view taking what it needs of the station from the context given here. Whoever may read
// the configuration sees the station as the file has it, what runs included; anybody else
// sees only what runs. Drawn afresh for each station, so nothing read for one is ever
// shown, or saved, as another's.
export function StationPage({ station, tile, loaded, readsFiles, editable, applies, approves, me, operates, revision, inside, go, onChanged }: Props) {
  const { t } = useI18n();
  // The versions only show, so they never hold the file as it was opened on.
  const editing = inside !== null && inside !== versions;
  const { detail, comparison, readAfter, reading, changed, save } = useStationRead(station, readsFiles, revision, editing, onChanged);
  const [changeWarnings, setChangeWarnings] = useState<Changed["warnings"]>([]);

  // Read once per file, so what is worked out from it is kept between renders.
  const file = useMemo(() => (readsFiles ? parseStation(detail?.offline ?? detail?.online ?? null) : null), [readsFiles, detail]);
  const applied = useMemo(() => (readsFiles ? parseStation(detail?.online ?? null) : null), [readsFiles, detail]);
  const pieces = useStationPieces(file);

  if (tile === null) {
    return (
      <PageFrame title={station} back={{ label: t("nav.stations"), onBack: () => go(null) }}>
        {loaded ? <p className={hint}>{t("stations.notFound")}</p> : <Loading>{t("dashboard.loading")}</Loading>}
      </PageFrame>
    );
  }

  const ready = !readsFiles || detail !== null;
  const differences = comparison?.differences ?? [];
  const open: OpenStation = {
    tile,
    readsFiles,
    ready,
    detail,
    file,
    applied,
    stationProblems: (detail?.errors ?? []).filter((error) => !within(error.path, "Transactions")),
    stationWarnings: (detail?.warnings ?? []).filter((warning) => !within(warning.path, "Transactions")),
    differences,
    comparedStamp: comparison?.stamp ?? null,
    cards: ready ? transactionCards(file, tile.live, detail?.errors ?? [], differences, applied) : [],
    changes: editable && file !== null && detail !== null && detail.offline !== null ? file : null,
    editable,
    applies,
    approves,
    me,
    operates,
    readAfter,
    reading,
    save,
    changed,
    listChanged: onChanged,
    go,
    changeWarnings,
    setChangeWarnings,
  };

  return (
    <PiecesContext value={pieces}>
      <OpenStationContext value={open}>
        {inside === settings ? (
          <OpenSettings />
        ) : inside === versions ? (
          <OpenVersions />
        ) : inside !== null ? (
          <OpenTransaction transaction={inside} />
        ) : (
          <StationTransactions />
        )}
      </OpenStationContext>
    </PiecesContext>
  );
}
