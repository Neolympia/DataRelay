import { createContext, useContext } from "react";
import type { Outcome } from "./access";
import type { Inside } from "./route";
import type { Changed, Difference, Saved, StationDetail, Tile } from "./stations";
import type { Problem, StationFile, TransactionCard } from "./transactions";

// The station open on the page, as each of its views sees it: what the list
// says of it, its file as read, and what may be done with it.
export type OpenStation = {
  tile: Tile;
  // Whether this account reads the station's files, or sees only what runs.
  readsFiles: boolean;
  // Whether the file has arrived, for an account that reads it.
  ready: boolean;
  detail: StationDetail | null;
  // The file on disk, or what runs when there is none.
  file: StationFile | null;
  // What runs.
  applied: StationFile | null;
  // What the server found about the station outside its transactions.
  stationProblems: Problem[];
  stationWarnings: Problem[];
  differences: Difference[];
  // The stamp of the file the differences are of, for applying it or an approval to name.
  comparedStamp: string | null;
  cards: TransactionCard[];
  // The file on disk when this account may change it; null otherwise: only a
  // file on disk is changed from here, never what runs.
  changes: StationFile | null;
  editable: boolean;
  applies: boolean;
  // Whether this account may approve what somebody else has saved, and its name.
  approves: boolean;
  me: string;
  // Whether this account may have a waiting station try to connect now.
  operates: boolean;
  // The count of saves the file shown was read after, and whether the last
  // save is still being read back.
  readAfter: number;
  reading: boolean;
  // Saves the file, and on success reads it again with the list of stations.
  save: (next: StationFile) => Promise<Outcome<Saved>>;
  // Reads the file again with the list, after a change made another way.
  changed: () => void;
  // Reads the list alone, after the station is gone.
  listChanged: () => void;
  go: (station: string | null, inside?: Inside) => void;
  // Kept while the station stays open, whichever of its views is shown: what
  // the last change to what runs left to look at, which the audit log keeps
  // for good.
  changeWarnings: Changed["warnings"];
  setChangeWarnings: (warnings: Changed["warnings"]) => void;
};

export const OpenStationContext = createContext<OpenStation | null>(null);

export function useOpenStation(): OpenStation {
  const open = useContext(OpenStationContext);
  if (open === null) {
    throw new Error("A station's view is drawn outside its station.");
  }
  return open;
}
