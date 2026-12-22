import { useEffect } from "react";
import { useI18n } from "./i18n";

// Names the browser's window after what is shown, most particular first, so
// a person with several tabs open, or a screen reader announcing the page,
// tells them apart. Null leaves the name to a page further in, which knows
// more of what it shows; an empty list is the studio's name alone.
export function usePageTitle(parts: readonly string[] | null) {
  const { t } = useI18n();
  const title = parts === null ? null : [...parts, t("app.title")].join(" · ");
  useEffect(() => {
    if (title !== null) {
      document.title = title;
    }
  }, [title]);
}
