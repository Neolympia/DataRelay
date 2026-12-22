import { useEffect, useState } from "react";
import type { Refused } from "./access";
import { countdown } from "./format";
import { isKey, useI18n } from "./i18n";
import { useFinding } from "./useFinding";

// A refusal the page knows is shown in the reader's language; anything else
// is shown as the server said it, so nothing is ever swallowed. A wait is
// shown as the time still left, not the time there was when it arrived.
export function useRefusal(): (refusal: Refused) => string {
  const { language, t } = useI18n();
  return (refusal) => {
    if (!isKey(refusal.code)) {
      return t("error.unexpected", { message: refusal.message || String(refusal.status) });
    }

    const until = refusal.values.until;
    return typeof until === "number" ? t(refusal.code, { ...refusal.values, time: countdown(until - Date.now(), language) }) : t(refusal.code, refusal.values);
  };
}

// Why a save of the station's file was refused: the station's errors when it
// carries them, or the refusal itself.
export function useSaveRefusal(): (refusal: Refused) => string {
  const explain = useRefusal();
  const explainFinding = useFinding();
  return (refusal) => (refusal.errors.length > 0 ? refusal.errors.map(explainFinding).join(" ") : refusal.code === null ? refusal.message : explain(refusal));
}

// Whether a refusal still holds the form shut. While it does, the page is
// redrawn every second so the countdown moves; once it runs out the form
// opens again by itself.
// The time is kept as state and moved on by the timer, so drawing the page
// never reads the clock itself. A lock is always in the future when it
// arrives, so a clock that is a little behind only ever errs by one tick.
export function useLockedBy(refusal: Refused | null): boolean {
  const until = typeof refusal?.values.until === "number" ? refusal.values.until : null;
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    if (until === null) {
      return;
    }
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [until]);

  return until !== null && until > now;
}
