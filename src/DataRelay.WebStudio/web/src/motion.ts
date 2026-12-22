import { useSyncExternalStore } from "react";

// Whether the page keeps still. It moves unless its person chose otherwise in
// their account, whatever their computer asks: the choice is the account's,
// kept with it on the server, and remembered here so the page opens as it was
// left before anybody signs in. The mark on the root element is what the
// styles read (the still: variant); useStill is what the scripts read.
const storageKey = "datarelay.still";
const listeners = new Set<() => void>();

function remembered(): boolean {
  try {
    return localStorage.getItem(storageKey) === "true";
  } catch {
    // Storage can be switched off; the page then moves until somebody signs in.
    return false;
  }
}

let still = remembered();
document.documentElement.toggleAttribute("data-still", still);

export function setStill(next: boolean) {
  if (next === still) {
    return;
  }
  still = next;
  document.documentElement.toggleAttribute("data-still", still);
  try {
    localStorage.setItem(storageKey, String(still));
  } catch {
    // Not remembered on this browser; the account still keeps it.
  }
  listeners.forEach((changed) => changed());
}

function subscribe(changed: () => void) {
  listeners.add(changed);
  return () => listeners.delete(changed);
}

export const useStill = () => useSyncExternalStore(subscribe, () => still);
