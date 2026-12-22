import { useCallback, useEffect, useRef, useState } from "react";
import { readDatabases, readStandings, sameName, type DatabaseList, type Standing } from "./databases";

// Longer than the server shares an answer for, so each reading finds a new one.
const readEvery = 30_000;

// The databases and whether they answer, asked again while the page is open and in
// sight: one nobody looks at asks nothing.
export function useDatabases() {
  const [list, setList] = useState<DatabaseList | null>(null);
  const [unreadable, setUnreadable] = useState(false);
  const [standings, setStandings] = useState<Standing[]>([]);

  // Counts what a person changed or checked. A reading begun before it may come back
  // after, held up by the very server that was wrong, with the answer of the old connection.
  const asked = useRef(0);

  const readNow = useCallback(async () => {
    const before = asked.current;
    const next = await readStandings();
    if (next !== null && before === asked.current) {
      setStandings(next);
    }
  }, []);

  useEffect(() => {
    void readDatabases().then((next) => {
      setList(next);
      setUnreadable(next === null);
    });
    const again = () => {
      if (document.visibilityState === "visible") {
        void readNow();
      }
    };
    again();
    const timer = window.setInterval(again, readEvery);
    document.addEventListener("visibilitychange", again);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", again);
    };
  }, [readNow]);

  const standingOf = (name: string) => standings.find((each) => sameName(each.name, name));

  // The answer to a database asked about by a person, in place of the one before.
  const answered = (standing: Standing) => {
    asked.current++;
    setStandings((before) => [...before.filter((each) => !sameName(each.name, standing.name)), standing]);
  };

  // After a change to the one named, what its old connection answered says nothing.
  const changed = (next: DatabaseList, name: string) => {
    asked.current++;
    setList(next);
    setStandings((before) => before.filter((each) => !sameName(each.name, name)));
    void readNow();
  };

  return { list, unreadable, standingOf, answered, changed };
}
