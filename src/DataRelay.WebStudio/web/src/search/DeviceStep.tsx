import { AddTile } from "../AddTile";
import type { Catalog } from "../catalog";
import { useI18n } from "../i18n";
import { pieceText } from "../pieceLabel";
import { useRefusal } from "../useRefusal";
import { DeviceTile } from "./DeviceTile";
import { deviceKey, type FoundDevice } from "./search";
import { SearchHead } from "./SearchHead";
import { SearchSources } from "./SearchSources";
import type { SearchInUse } from "./useSearch";
import { Problem } from "../Problem";
import { StatusMark } from "../StatusMark";

type Props = { known: Catalog | null | undefined; inUse: SearchInUse; onChoose: (device: FoundDevice) => void; onManual: () => void };

// The first step of a new station: the devices found, and always the way to
// go on without one, then where the search looks, which matters less.
export function DeviceStep({ known, inUse, onChoose, onManual }: Props) {
  const { t } = useI18n();
  const explainRefusal = useRefusal();
  const { search, refused } = inUse;

  // A probe or a protocol as the catalog labels it.
  function pieceName(name: string) {
    const piece = [...(known?.probes ?? []), ...(known?.protocols ?? [])].find((each) => each.name === name);
    return piece ? pieceText(t, piece.label) : name;
  }

  return (
    <>
      <SearchHead search={search} pieceName={pieceName} onStop={() => void inUse.stop()} onRepeat={() => void inUse.repeat()} />
      {refused && <Problem className="mb-4">{explainRefusal(refused)}</Problem>}
      {search?.leftOut && (
        <p className="mb-4 flex items-center gap-2 text-small text-warn">
          <StatusMark shape="warn" className="text-warn" />
          {t("search.leftOut")}
        </p>
      )}
      {/* Every row as tall as the tallest, as the stations' grid. */}
      <div className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,16rem),1fr))] gap-3 sm:auto-rows-fr">
        {known &&
          search?.devices.map((device) => (
            <DeviceTile
              key={deviceKey(device)}
              known={known}
              device={device}
              running={search.state === "Running"}
              pieceName={pieceName}
              onChoose={() => onChoose(device)}
            />
          ))}
        <AddTile label={t("search.manual")} among="device" onAdd={onManual} />
      </div>
      <SearchSources known={known} inUse={inUse} pieceName={pieceName} />
    </>
  );
}
