import { useCallback, useState } from "react";
import { useI18n, type Language } from "./i18n";

// Changing the page's language, however it is offered: onChange hears of it once the page
// shows it. A language whose file did not arrive is told by notLoaded, since the page
// stays in the one it shows and the choice would otherwise look ignored.
export function useLanguageChoice(onChange?: (language: Language) => void) {
  const { language, setLanguage } = useI18n();
  const [notLoaded, setNotLoaded] = useState(false);

  function choose(code: Language) {
    setNotLoaded(false);
    if (code !== language) {
      void setLanguage(code).then((loaded) => {
        setNotLoaded(!loaded);
        if (loaded) {
          onChange?.(code);
        }
      });
    }
  }

  const forget = useCallback(() => setNotLoaded(false), []);
  return { language, choose, notLoaded, forget };
}
