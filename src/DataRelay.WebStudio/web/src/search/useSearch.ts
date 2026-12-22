import { useCallback, useEffect, useReducer, useRef, useState } from "react";
import type { Refused } from "../access";
import { arrived, goesOn, rangeName, searches, type ProbeFields, type Search, type Searching } from "./search";

type Change = { search: Search | null } | { ranges: (before: string[]) => string[] };

function changed(before: Searching, change: Change): Searching {
  return "search" in change ? arrived(before, change.search) : { ...before, ranges: change.ranges(before.ranges) };
}

const readEvery = 1000;

// The search shared by everybody, read again every second; opened with none
// to show, it begins one, and only then: a window left open must not search
// the plant's network again each time the results are no longer kept.
export function useSearch() {
  const [searching, change] = useReducer(changed, { search: null, ranges: [] });
  const [fields, setFields] = useState<ProbeFields>({});
  const [refused, setRefused] = useState<Refused | null>(null);

  const readNow = useCallback(async () => {
    const answer = await searches.read();
    if (answer !== null) {
      change({ search: answer.search });
    }
    return answer;
  }, []);

  const begin = useCallback(
    async (ranges: string[], typed: ProbeFields) => {
      const outcome = await searches.start(ranges, typed);
      if (outcome.ok) {
        await readNow();
      }
      return outcome;
    },
    [readNow],
  );

  const start = useCallback(
    async (ranges: string[], typed: ProbeFields) => {
      const outcome = await begin(ranges, typed);
      setRefused(outcome.ok ? null : outcome);
      return outcome.ok;
    },
    [begin],
  );

  useEffect(() => {
    let open = true;
    let first = true;
    let timer: number | undefined;
    async function again() {
      const answer = await readNow();
      if (open && first && answer !== null) {
        first = false;
        if (answer.search === null) {
          await start([], {});
        }
      }
      if (open) {
        timer = window.setTimeout(() => void again(), readEvery);
      }
    }
    void again();
    return () => {
      open = false;
      window.clearTimeout(timer);
    };
  }, [readNow, start]);

  // Once for each search that ended: a refusal is shown, not asked again
  // every second.
  const wentOnFrom = useRef<string | null>(null);
  useEffect(() => {
    const ended = searching.search?.started ?? null;
    if (goesOn(searching) && wentOnFrom.current !== ended) {
      wentOnFrom.current = ended;
      void start(searching.ranges, fields);
    }
  }, [searching, fields, start]);

  return {
    ...searching,
    fields,
    refused,
    setField: (probe: string, key: string, value: string) => setFields((before) => ({ ...before, [probe]: { ...before[probe], [key]: value } })),
    repeat: () => start(searching.ranges, fields),
    stop: async () => {
      const outcome = await searches.stop();
      setRefused(outcome.ok ? null : outcome);
      if (outcome.ok) {
        change({ search: outcome.data.search });
      }
    },
    // The server reads a range even while a search runs, so a wrong one is
    // refused when it is added, and the refusal belongs to the range typed;
    // a good one then waits for that search's end.
    addRange: async (first: string, last: string): Promise<Refused | null> => {
      const name = rangeName(first, last);
      const outcome = await begin([...new Set([...searching.ranges, name])], fields);
      if (!outcome.ok) {
        return outcome;
      }
      setRefused(null);
      change({ ranges: (before) => [...new Set([...before, name])] });
      return null;
    },
    removeRange: (name: string) => change({ ranges: (before) => before.filter((each) => each !== name) }),
  };
}

export type SearchInUse = ReturnType<typeof useSearch>;
