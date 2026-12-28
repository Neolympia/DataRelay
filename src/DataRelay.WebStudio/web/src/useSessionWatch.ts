import { useEffect } from "react";
import { onSessionChange, readAccess, type Access } from "./access";

// How often the page looks whether its person is still signed in.
const everyMs = 60_000;

// What says somebody is at the page.
const acts = ["pointerdown", "keydown", "wheel"] as const;

// Who the page is open for, and what they may do.
const seat = (user: Access["user"]): string | null => (user === null ? null : JSON.stringify([user.name, user.role, user.capabilities]));

// While somebody is signed in, looks whether they still are: on a timer, when
// the page is looked at again, when another tab signs out or in, and when a call
// is refused for want of a session. changed gets the new answer only when it is
// another person's, nobody's, or gives other powers: what is on the page, a key
// shown once included, is not for whoever comes next. Whoever types or points
// keeps the session as any request of theirs does, so a long edit is not lost
// for having asked the studio nothing; a page nobody touches lets it end.
export function useSessionWatch(user: Access["user"], changed: (next: Access) => void, unreachable: () => void) {
  const open = seat(user);

  useEffect(() => {
    if (open === null) {
      return;
    }
    let stopped = false;
    let attended = false;
    const act = () => {
      attended = true;
    };
    const look = () => {
      const unattended = !attended;
      attended = false;
      readAccess(unattended)
        .then((next) => {
          if (!stopped && seat(next.user) !== open) {
            changed(next);
          }
        })
        .catch(() => {
          if (!stopped) {
            unreachable();
          }
        });
    };
    const seen = () => {
      if (document.visibilityState === "visible") {
        look();
      }
    };

    const timer = setInterval(look, everyMs);
    const forget = onSessionChange(look);
    window.addEventListener("focus", look);
    document.addEventListener("visibilitychange", seen);
    for (const each of acts) {
      window.addEventListener(each, act, { capture: true, passive: true });
    }
    return () => {
      stopped = true;
      clearInterval(timer);
      forget();
      window.removeEventListener("focus", look);
      document.removeEventListener("visibilitychange", seen);
      for (const each of acts) {
        window.removeEventListener(each, act, { capture: true });
      }
    };
  }, [open, changed, unreachable]);
}
