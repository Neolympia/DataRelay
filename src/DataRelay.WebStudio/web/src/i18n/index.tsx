import { createContext, Fragment, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import type { Key } from "./en";
import { english, loadCatalogue, pickLanguage, translate, translateParts, type Catalogue, type Language, type Translate } from "./core";

export { isKey, isLanguage, languages, type Language, type Translate } from "./core";

const storageKey = "datarelay.language";

function initialLanguage(): Language {
  let saved: string | null = null;
  try {
    saved = localStorage.getItem(storageKey);
  } catch {
    // Storage can be switched off; the browser's preference still works.
  }
  return pickLanguage(saved, navigator.languages ?? [navigator.language]);
}

// The language the page opens in, loaded before anything is shown so the
// page never flashes English first. A file that does not arrive leaves the
// page in English, which it carries, rather than blank: the page then says
// for itself that DataRelay does not answer. The document says its language
// at once, since a browser reads it as the document loads, before the file has
// come, and would offer to translate from English a page that is not in it.
export function startingCatalogue(): Promise<Catalogue> {
  const language = initialLanguage();
  document.documentElement.lang = language;
  return loadCatalogue(language).catch(() => english);
}

type I18n = {
  language: Language;
  // Resolves false when the language could not be loaded and is still the
  // last one asked for; the page then stays in the one it shows.
  setLanguage: (language: Language) => Promise<boolean>;
  t: Translate;
  // A text whose gaps may hold more than text, such as a station's name marked
  // never to be translated (GivenName), inside a sentence that is.
  tn: (key: Key, values: Record<string, ReactNode>) => ReactNode;
};

const Context = createContext<I18n | null>(null);

// English unless told otherwise, so a component's test reads the reference
// texts without waiting for anything.
export function I18nProvider({ initial = english, children }: { initial?: Catalogue; children: ReactNode }) {
  const [catalogue, setCatalogue] = useState<Catalogue>(initial);
  // The last language asked for: one that arrives after a later choice is
  // dropped, so the page ends on the last choice whatever order files load in.
  const wanted = useRef<Language>(initial.language);

  useEffect(() => {
    document.documentElement.lang = catalogue.language;
  }, [catalogue]);

  const setLanguage = useCallback(async (next: Language) => {
    wanted.current = next;
    let loaded: Catalogue;
    try {
      loaded = await loadCatalogue(next);
    } catch {
      // A choice already replaced by a later one has nothing left to report.
      return wanted.current !== next;
    }
    if (wanted.current === next) {
      setCatalogue(loaded);
      try {
        localStorage.setItem(storageKey, next);
      } catch {
        // Not remembered on this browser; the account still keeps it.
      }
    }
    return true;
  }, []);

  const value = useMemo<I18n>(
    () => ({
      language: catalogue.language,
      setLanguage,
      t: (key, values) => translate(catalogue, key, values),
      tn: (key, values) => translateParts(catalogue, key, values).map((part, index) => <Fragment key={index}>{part}</Fragment>),
    }),
    [catalogue, setLanguage],
  );

  return <Context.Provider value={value}>{children}</Context.Provider>;
}

export function useI18n(): I18n {
  const context = useContext(Context);
  if (context === null) {
    throw new Error("useI18n needs an I18nProvider above it.");
  }
  return context;
}
