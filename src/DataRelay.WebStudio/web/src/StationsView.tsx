import { lazy, Suspense, useCallback, useEffect, useState, type ReactNode } from "react";
import type { Capability } from "./access";
import { AddTile } from "./AddTile";
import { useI18n } from "./i18n";
import { LiveNews } from "./LiveNews";
import { Loading } from "./Loading";
import { settings, versions, type Inside } from "./route";
import { StationPage } from "./StationPage";
import { StationsHeading } from "./StationsHeading";
import { attentionFirst, attentionOf, listStations, tiles, type StationList } from "./stations";
import { StationTile } from "./StationTile";
import { StatusMark } from "./StatusMark";
import { hint } from "./ui";
import { useClock, useEngine } from "./useEngine";
import { usePageTitle } from "./usePageTitle";

// The new station's window, with the search for devices, opens only from "Add station": it is
// fetched then, so the first opening serves the home alone.
const NewStationDialog = lazy(() => import("./NewStationDialog").then((module) => ({ default: module.NewStationDialog })));

// Only for whoever may manage the databases, so the others never fetch it.
const DatabasesPanel = lazy(() => import("./databases/DatabasesPanel").then((module) => ({ default: module.DatabasesPanel })));

// How often the files are read again while one waits for an approval: whoever saved it
// has the page open on it, and somebody else approves it from another.
const approvalMs = 10_000;

type Props = {
  me: string;
  can: (capability: Capability) => boolean;
  station: string | null;
  inside: Inside;
  open: (station: string | null, inside?: Inside) => void;
  onLost: () => void;
  // What the studio says over every page, under the home's title as under every other page's.
  notices: ReactNode;
};

// Every station as a tile, and one station opened. The live state and the
// list of files are held here, above both, so opening a station and coming
// back never waits for either again.
export function StationsView({ me, can, station, inside, open, onLost, notices }: Props) {
  const { t } = useI18n();
  const { snapshot, online } = useEngine(onLost);
  const [list, setList] = useState<StationList | null>(null);
  const [adding, setAdding] = useState(false);
  useClock();

  const readsFiles = can("ViewConfiguration");
  const reload = useCallback(() => {
    if (readsFiles) {
      void listStations().then((next) => {
        if (next !== null) {
          setList(next);
        }
      });
    }
  }, [readsFiles]);

  // The files change through this page, or by hand on the disk; a station
  // starting or stopping is the cue to read them again.
  const running = snapshot?.stations.map((live) => live.name).join("\n");
  // Only read while the studio answers, and again as soon as it is back;
  // a read that fails leaves what is shown as it was.
  const cue = online ? running : undefined;
  useEffect(() => {
    if (cue !== undefined) {
      reload();
    }
  }, [reload, cue]);

  // Others save and approve without a word to this page, so the files are read again as
  // somebody comes back to it, and on their own while one waits for an approval.
  const answers = cue !== undefined;
  const waits = list?.stations.some((each) => each.approval !== null && each.approval.given === null) ?? false;
  useEffect(() => {
    if (!answers) {
      return;
    }
    window.addEventListener("focus", reload);
    const timer = waits ? setInterval(reload, approvalMs) : undefined;
    return () => {
      window.removeEventListener("focus", reload);
      clearInterval(timer);
    };
  }, [reload, answers, waits]);

  const all = tiles(snapshot, list);
  const loaded = snapshot !== null && (!readsFiles || list !== null);
  const addable = can("EditConfiguration") && list !== null;
  const opened = station === null ? null : (all.find((tile) => tile.key === station) ?? null);

  // An opened station names the window, with the page of it that is shown.
  const within = inside === settings ? [t("settings.title")] : inside === versions ? [t("versions.title")] : inside !== null ? [inside] : [];
  usePageTitle(station === null ? null : [...within, opened?.name ?? station]);

  // Said to a screen reader on every page of the stations, the grid or one opened.
  const news = <LiveNews snapshot={snapshot} online={online} />;

  if (station !== null) {
    return (
      <>
        {news}
        {notices}
        <StationPage
          key={station}
          station={station}
          tile={opened}
          loaded={loaded}
          readsFiles={readsFiles}
          editable={addable}
          applies={can("ApplyConfiguration")}
          approves={can("ApproveStations")}
          me={me}
          operates={can("OperateStations")}
          // Another's save or approval is a file to read again as much as a start is.
          revision={cue === undefined ? undefined : `${cue}\n${JSON.stringify(opened?.approval ?? null)}`}
          inside={inside}
          go={open}
          onChanged={reload}
        />
      </>
    );
  }

  const connected = all.filter((tile) => tile.state === "Connected").length;
  const failures = all.reduce((sum, tile) => sum + tile.failures, 0);
  const attention = all.filter((tile) => attentionOf(tile) !== null).length;

  return (
    <>
      {news}
      <StationsHeading loaded={loaded} connected={connected} total={all.length} attention={attention} failures={failures} online={online} />

      {notices}

      {/* The databases stand in a column of their own beside the stations, and under them
          where there is no room for both. */}
      <div className={can("ManageCredentials") ? "grid gap-x-8 gap-y-10 xl:grid-cols-[minmax(0,1fr)_21rem]" : undefined}>
        <div className="space-y-5">
          {/* With no station, who can add one is told what a station is beside the place for it;
              anybody else, who adds them. */}
          {!loaded ? (
            <Loading>{t("dashboard.loading")}</Loading>
          ) : all.length === 0 && !addable ? (
            <div className="space-y-2">
              <p className="flex items-center gap-2 font-mono text-label uppercase text-text-muted">
                <StatusMark shape="hollow" className="text-text-dim" />
                {t("dashboard.noStations")}
              </p>
              <p className={`max-w-[65ch] ${hint}`}>{t("dashboard.noStationsWho")}</p>
            </div>
          ) : (
            <>
              {all.length === 0 && <p className={`max-w-[65ch] ${hint}`}>{t("stations.emptyIntro")}</p>}
              {/* Every row as tall as the tallest, so a row of lit tiles and one of quiet ones line up; one column on a phone keeps each tile its own height. */}
              <div className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,19rem),1fr))] gap-3.5 sm:auto-rows-fr">
                {attentionFirst(all).map((tile) => (
                  <StationTile key={tile.key} tile={tile} />
                ))}
                {addable && <AddTile label={t("stations.add")} among="station" onAdd={() => setAdding(true)} />}
              </div>
            </>
          )}
        </div>
        {can("ManageCredentials") && (
          <Suspense fallback={<Loading>{t("page.loading")}</Loading>}>
            <DatabasesPanel />
          </Suspense>
        )}
      </div>

      {adding && (
        <Suspense fallback={<Loading>{t("page.loading")}</Loading>}>
          <NewStationDialog
            onClose={() => setAdding(false)}
            onCreated={(id) => {
              setAdding(false);
              reload();
              open(id);
            }}
          />
        </Suspense>
      )}
    </>
  );
}
