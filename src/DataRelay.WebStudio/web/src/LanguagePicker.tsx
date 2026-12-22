import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { Chevron } from "./Chevron";
import { Flag } from "./Flag";
import { isLanguage, languages, useI18n, type Language } from "./i18n";
import { forcedSelection, notice } from "./ui";
import { useDismiss } from "./useDismiss";

// The chips across the menu, which the arrows up and down move by.
const columns = 3;

// On every screen, the sign-in and the first account included: whoever
// installs DataRelay must be able to read it before they have an account.
//
// A menu of its own rather than the browser's <select>: the languages are
// cut chips, the stations' tile in small, three across, each its code in
// capitals over its name in its own script, so a reader finds theirs at a
// glance and a finger hits it. It keeps what the <select> gave for free:
// arrows (across and down the grid), Enter and Escape from the keyboard, and
// roles a screen reader understands. Compact is for the top bar: a chip of
// the code, with a square for each language and the one shown lit.
export function LanguagePicker({ onChange, compact = false }: { onChange?: (language: Language) => void; compact?: boolean }) {
  const { language, setLanguage, t } = useI18n();
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  // A language whose file did not arrive: said under the button, since the
  // page stays in the one it shows and the choice would otherwise look ignored.
  const [notLoaded, setNotLoaded] = useState(false);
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
    setNotLoaded(false);
    setOpen(true);
  }

  function choose(code: Language) {
    dismiss(true);
    if (code !== language) {
      void setLanguage(code).then((loaded) => {
        setNotLoaded(!loaded);
        if (loaded) {
          onChange?.(code);
        }
      });
    }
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
      choose(languages[active].code);
    } else if (event.key === "Tab") {
      dismiss(true);
    }
  }

  return (
    <div ref={root} className="relative">
      <button
        ref={button}
        type="button"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={id}
        // The code shown in the compact form is part of the name, so a voice that says it finds it.
        aria-label={`${t("language.label")}: ${current.name}, ${current.code}`}
        title={t("language.label")}
        onClick={() => (open ? setOpen(false) : show())}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            show();
          }
        }}
        className={`flex min-h-11 items-center transition-colors ${compact ? "tile gap-2.5 bg-(--face) px-3 text-text [--cut:8px]" : "gap-2 border border-line bg-plate pl-2 pr-3 font-sans text-small text-text hover:border-line-strong hover:bg-plate-raised"}`}
      >
        {compact ? (
          <>
            {/* A code, never a word: a browser's translator would turn "IT" into a pronoun. */}
            <span translate="no" className="font-display text-block-title font-extrabold uppercase tracking-wide">
              {current.code}
            </span>
            <span aria-hidden="true" className="grid grid-cols-3 gap-0.5">
              {languages.map(({ code }) => (
                <span key={code} className={`size-1.5 ${code === current.code ? "bg-acid forced-colors:bg-[CanvasText]" : "bg-line"}`} />
              ))}
            </span>
          </>
        ) : (
          <>
            <Flag language={current.code} />
            <span lang={current.code} translate="no">
              {current.name}
            </span>
            <Chevron open={open} className="text-text-dim" />
          </>
        )}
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
              choose(option.lang);
            }
          }}
          className="tile absolute right-0 top-full z-30 mt-2 grid w-[min(23.25rem,calc(100vw-2rem))] grid-cols-3 gap-1.5 bg-plate p-2.5 font-sans normal-case [--cut:16px] focus:outline-hidden"
        >
          {languages.map(({ code, name }, index) => (
            <li
              key={code}
              id={`${id}-${code}`}
              role="option"
              aria-selected={code === language}
              lang={code}
              onPointerEnter={() => setActive(index)}
              // The one shown is a field of acid; the one the arrows or the pointer are on, a step lighter.
              className={`tile flex min-h-20 cursor-pointer flex-col justify-between gap-2 px-3 pb-3 pt-2.5 [--cut:12px] ${
                code === language ? "bg-acid text-on-bright" : index === active ? "bg-line text-text" : "bg-plate-raised text-text"
              } ${index === active ? forcedSelection : ""}`}
            >
              <span aria-hidden="true" className="font-display text-section-title font-extrabold uppercase tracking-wide">
                {code}
              </span>
              <span className="text-row font-semibold">{name}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
