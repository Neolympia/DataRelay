import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { isLanguage, languages, useI18n, type Language } from "./i18n";
import { LanguageName } from "./LanguageName";
import { forcedSelection, languageChip, notice } from "./ui";
import { useDismiss } from "./useDismiss";
import { useLanguageChoice } from "./useLanguageChoice";

// The chips across the menu, which the arrows up and down move by.
const columns = 3;

// In the bar of every screen, the sign-in and the first account included:
// whoever installs DataRelay must be able to read it before they have an
// account. A chip of the code, with a square for each language and the one
// shown lit.
//
// A menu of its own rather than the browser's <select>: the languages are
// chips three across, which a finger hits. It keeps what the <select> gave
// for free: arrows (across and down the grid), Enter and Escape from the
// keyboard, and roles a screen reader understands.
export function LanguagePicker({ onChange }: { onChange?: (language: Language) => void }) {
  const { t } = useI18n();
  const { language, choose, notLoaded, forget } = useLanguageChoice(onChange);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const list = useRef<HTMLUListElement>(null);
  const id = useId();
  const current = languages.find((candidate) => candidate.code === language) ?? languages[0];

  useEffect(() => {
    if (open) {
      list.current?.focus();
    }
  }, [open]);
  const dismiss = useCallback((refocus: boolean) => {
    setOpen(false);
    if (refocus) {
      button.current?.focus();
    }
  }, []);
  useDismiss(open, root, dismiss);

  function show() {
    setActive(
      Math.max(
        0,
        languages.findIndex((candidate) => candidate.code === language),
      ),
    );
    forget();
    setOpen(true);
  }

  function pick(code: Language) {
    dismiss(true);
    choose(code);
  }

  function onListKey(event: KeyboardEvent) {
    const last = languages.length - 1;
    const moves: Record<string, number> = {
      ArrowRight: active + 1,
      ArrowLeft: active - 1,
      ArrowDown: active + columns,
      ArrowUp: active - columns,
      Home: 0,
      End: last,
    };
    if (event.key in moves) {
      event.preventDefault();
      setActive(Math.min(last, Math.max(0, moves[event.key])));
    } else if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      pick(languages[active].code);
    } else if (event.key === "Tab") {
      dismiss(true);
    }
  }

  return (
    <div ref={root} className="relative shrink-0">
      <button
        ref={button}
        type="button"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={id}
        // The code shown is part of the name, so a voice that says it finds it.
        aria-label={`${t("language.label")}: ${current.name}, ${current.code}`}
        title={t("language.label")}
        onClick={() => (open ? setOpen(false) : show())}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            show();
          }
        }}
        className="tile flex min-h-11 items-center gap-2.5 bg-(--face) px-3 text-text transition-colors [--cut:8px]"
      >
        {/* A code, never a word: a browser's translator would turn "IT" into a pronoun. */}
        <span translate="no" className="font-display text-block-title font-extrabold uppercase tracking-wide">
          {current.code}
        </span>
        <span aria-hidden="true" className="grid grid-cols-3 gap-0.5">
          {languages.map(({ code }) => (
            <span key={code} className={`size-1.5 ${code === current.code ? "bg-acid forced-colors:bg-[CanvasText]" : "bg-line"}`} />
          ))}
        </span>
      </button>

      {notLoaded && (
        <p role="alert" className={`${notice} absolute right-0 z-20 mt-2 w-72 bg-plate font-sans normal-case`}>
          {t("language.notLoaded")}
        </p>
      )}

      {open && (
        <ul
          // Each language is named in itself: a browser's translator must leave every name as it is.
          translate="no"
          ref={list}
          id={id}
          role="listbox"
          tabIndex={-1}
          aria-label={t("language.label")}
          aria-activedescendant={`${id}-${languages[active].code}`}
          onKeyDown={onListKey}
          // A click is on an option, named by the language it is written in.
          onClick={(event) => {
            const option = (event.target as Element).closest<HTMLElement>('[role="option"]');
            if (option !== null && isLanguage(option.lang)) {
              pick(option.lang);
            }
          }}
          className="tile absolute right-0 top-full z-30 mt-2 grid w-[min(23.25rem,calc(100vw-2rem))] grid-cols-3 gap-1.5 bg-plate p-2.5 font-sans normal-case [--cut:16px] focus:outline-hidden"
        >
          {languages.map((each, index) => (
            <li
              key={each.code}
              id={`${id}-${each.code}`}
              role="option"
              aria-selected={each.code === language}
              lang={each.code}
              onPointerEnter={() => setActive(index)}
              // The one shown is a field of acid; the one the arrows or the pointer are on, a step lighter.
              className={`${languageChip} ${
                each.code === language ? "bg-acid text-on-bright" : index === active ? "bg-line text-text" : "bg-plate-raised text-text"
              } ${index === active ? forcedSelection : ""}`}
            >
              <LanguageName {...each} />
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
