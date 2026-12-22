import { useCallback, useEffect, useState } from "react";
import { useI18n } from "../i18n";

// What a page about a copy shows: its status, read once and again on request
// (a failed read keeps the last one), and a moment as this language writes it.
export function useCopyStatus<T>(readStatus: () => Promise<T | null>) {
  const { language } = useI18n();
  const [status, setStatus] = useState<T | null>(null);

  const reload = useCallback(() => {
    void readStatus().then((next) => {
      if (next !== null) {
        setStatus(next);
      }
    });
  }, [readStatus]);

  useEffect(reload, [reload]);

  const date = (instant: string) => new Intl.DateTimeFormat(language, { dateStyle: "medium", timeStyle: "short" }).format(new Date(instant));

  return { status, reload, date };
}
