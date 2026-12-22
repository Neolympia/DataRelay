import { useEffect, useRef, useState } from "react";
import type { Outcome } from "./access";
import { compareStation, readStation, type Saved, stations, type StationComparison, type StationDetail } from "./stations";

// A station's file and its comparison with what runs, read again whenever the
// studio's revision moves, a change is made from here (`changed`), or an
// editor of the station closes. While one is open (`editing`) the file shown
// stays the one it was opened on, whatever others save meanwhile: a save is
// made from that one, and the studio refuses it if the file has changed.
export function useStationRead(key: string, readsFiles: boolean, revision: string | undefined, editing: boolean, onChanged: () => void) {
  const [detail, setDetail] = useState<StationDetail | null>(null);
  const [comparison, setComparison] = useState<StationComparison | null>(null);
  const [saves, setSaves] = useState(0);
  // The count of saves the file shown was read after.
  const [readAfter, setReadAfter] = useState(-1);
  const shownAfter = useRef(-1);
  // The version of the file what is on the page was made from.
  const version = useRef<string | null>(null);
  const open = useRef(editing);
  const [closed, setClosed] = useState(0);

  // A change to the file reads the file again here, and the list of
  // stations, which says whether the station differs from what runs and can
  // be applied.
  const changed = () => {
    setSaves((count) => count + 1);
    onChanged();
  };

  useEffect(() => {
    open.current = editing;
    return editing ? () => setClosed((count) => count + 1) : undefined;
  }, [editing]);

  useEffect(() => {
    // No revision means the studio is not answering: reading now would only
    // replace what is shown, an open editor included, with nothing.
    if (!readsFiles || revision === undefined) {
      return;
    }
    let cancelled = false;
    void Promise.all([readStation(key), compareStation(key)]).then(([read, compared]) => {
      if (cancelled || read === null) {
        return;
      }
      const others = open.current && version.current !== null && read.version !== version.current;
      if (others && saves === shownAfter.current) {
        return;
      }
      if (!others) {
        version.current = read.version;
      }
      shownAfter.current = saves;
      setDetail(read);
      setComparison(compared);
      setReadAfter(saves);
    });
    return () => {
      cancelled = true;
    };
  }, [readsFiles, key, revision, saves, closed]);

  // Outside an editor nothing is lost by reading the file again when somebody
  // else has changed it, so trying again is made on what it holds now.
  const save = async (next: object): Promise<Outcome<Saved>> => {
    const outcome = await stations.save(key, next, version.current ?? "");
    if (outcome.ok) {
      version.current = outcome.data.version;
      changed();
    } else if (outcome.status === 409 && !open.current) {
      changed();
    }
    return outcome;
  };

  return { detail, comparison, readAfter, reading: readsFiles && readAfter !== saves, changed, save };
}
