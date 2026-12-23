import { useCallback, useEffect, useRef, useState } from "react";

// Where the person is, kept in the address after "#": "#/stations",
// "#/stations/line1", "#/stations/line1/Load", "#/stations/line1/:settings",
// "#/stations/line1/:versions", "#/certificates", "#/users", "#/backup",
// "#/audit". The browser's back button and a reload then work as anyone
// expects, with no router library to carry.
export type Route = { view: string | null; station: string | null; inside: Inside };

// Stand for a station's settings and its versions where a transaction's name
// would go.
export const settings: unique symbol = Symbol("settings");
export const versions: unique symbol = Symbol("versions");

// What is open inside a station: a transaction by its name, one of its own
// pages, or nothing.
export type Inside = string | typeof settings | typeof versions | null;

// A transaction may be called anything, "settings" included, so a station's
// own pages have segments no name can be written as: a name's colon is
// always encoded, and the segment is recognised before decoding.
const ownPages = [
  { page: settings, segment: ":settings" },
  { page: versions, segment: ":versions" },
] as const;

export function parseRoute(hash: string): Route {
  const [view, station, inside] = hash
    .replace(/^#\/?/, "")
    .split("/")
    .filter((part) => part !== "");
  const stations = decode(view) === "stations" && station !== undefined;
  return {
    view: view === undefined ? null : decode(view),
    station: stations ? decode(station) : null,
    inside: stations && inside !== undefined ? (ownPages.find((own) => own.segment === inside)?.page ?? decode(inside)) : null,
  };
}

function decode(part: string): string {
  try {
    return decodeURIComponent(part);
  } catch {
    return part;
  }
}

export function routeHash(view: string, station?: string | null, inside?: Inside): string {
  const parts = [view, station].filter((part): part is string => !!part).map(encodeURIComponent);
  if (station && inside) {
    parts.push(typeof inside === "string" ? encodeURIComponent(inside) : ownPages.find((own) => own.page === inside)!.segment);
  }
  return `#/${parts.join("/")}`;
}

export type Go = (view: string, station?: string | null, inside?: Inside) => void;

// Whether the page shown holds changes not yet saved, which leaving it would
// lose. One page edits at a time, so one flag is enough.
let unsaved = false;

// Held while a page has changes to lose: going elsewhere in the studio then
// asks first, and so does closing or reloading the browser's tab, with the
// browser's own words, which no page can change.
export function useUnsavedChanges(held: boolean) {
  useEffect(() => {
    if (!held) {
      return;
    }
    unsaved = true;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => {
      unsaved = false;
      window.removeEventListener("beforeunload", warn);
    };
  }, [held]);
}

// A departure waiting for the person to say whether the changes may go.
export type Leaving = { stay: () => void; leave: () => void };

export function useRoute(): { route: Route; go: Go; leave: (action: () => void) => void; leaving: Leaving | null } {
  const [route, setRoute] = useState(() => parseRoute(window.location.hash));
  const [pending, setPending] = useState<(() => void) | null>(null);
  // The address of the page shown, to come back to.
  const here = useRef(window.location.hash);

  const leave = useCallback((action: () => void) => {
    if (unsaved) {
      setPending(() => action);
    } else {
      action();
    }
  }, []);

  useEffect(() => {
    // The browser's back and forward buttons have already moved the address
    // when this hears of it: it goes back to the page with the changes until
    // the person decides.
    const follow = () => {
      const target = window.location.hash;
      if (unsaved && target !== here.current) {
        window.history.pushState(null, "", here.current === "" ? window.location.pathname : here.current);
        setPending(() => () => {
          window.location.hash = target;
        });
        return;
      }
      here.current = target;
      setRoute(parseRoute(target));
    };
    window.addEventListener("hashchange", follow);
    return () => window.removeEventListener("hashchange", follow);
  }, []);

  const go = useCallback<Go>(
    (view, station, inside) => {
      const target = routeHash(view, station, inside);
      if (target !== window.location.hash) {
        leave(() => {
          window.location.hash = target;
        });
      }
    },
    [leave],
  );

  // Once the person lets the changes go, nothing asks again on the way out:
  // the page that held them is about to close.
  const leaving =
    pending === null
      ? null
      : {
          stay: () => setPending(null),
          leave: () => {
            unsaved = false;
            setPending(null);
            pending();
          },
        };

  return { route, go, leave, leaving };
}
