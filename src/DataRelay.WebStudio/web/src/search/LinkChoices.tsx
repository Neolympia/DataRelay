import { useEffect, useId, useRef, useState } from "react";
import type { ProtocolInfo } from "../catalog";
import { useI18n } from "../i18n";
import { pieceText } from "../pieceLabel";
import { ProtectionMeter } from "../ProtectionMeter";
import { forcedSelection } from "../ui";
import type { LinkChoice } from "./link";

type Props = {
  protocol: ProtocolInfo;
  choices: LinkChoice[];
  // Whether the PLC was heard, and whether it is being asked.
  heard: boolean;
  asking: boolean;
  onPick: (key: string, value: string) => void;
};

const option = `flex min-h-11 cursor-pointer items-center justify-between gap-3 border border-transparent px-3 font-mono text-small text-text-muted has-checked:border-acid has-checked:bg-plate has-checked:text-text has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-acid hover:has-[:not(:checked)]:bg-plate ${forcedSelection}`;

// The protocol on the cable between the PLC and the new station, which opens
// the choices of its section: what the PLC offers, each with how well it
// protects the link, the one set shown on the cable when closed. It closes
// once a choice is picked, with Escape, which would otherwise close the
// window, or with a click elsewhere.
export function LinkChoices({ protocol, choices, heard, asking, onPick }: Props) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const panel = useId();
  const box = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  // An arrow key moves the choice, which the browser tells as a click: the
  // list stays open for the next one. A click, Space or Enter picks and closes.
  const arrowed = useRef(false);
  const close = () => {
    setOpen(false);
    button.current?.focus();
  };

  useEffect(() => {
    if (!open) {
      return;
    }
    const away = (event: PointerEvent) => {
      if (!box.current?.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    // Taken before the window sees it, which would close itself.
    const escape = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        event.preventDefault();
        event.stopPropagation();
        setOpen(false);
        button.current?.focus();
      }
    };
    document.addEventListener("pointerdown", away);
    document.addEventListener("keydown", escape, true);
    return () => {
      document.removeEventListener("pointerdown", away);
      document.removeEventListener("keydown", escape, true);
    };
  }, [open]);

  const label = pieceText(t, protocol.label);
  if (choices.length === 0) {
    return <span className="relative border border-cyan bg-ground px-2.5 py-1.5 font-mono text-label uppercase text-cyan">{label}</span>;
  }

  const noneOffered = choices.some((each) => each.noneOffered);
  const state = asking ? t("link.asking") : noneOffered ? t("link.noneOffered") : heard ? t("link.offered") : t("link.unknown");

  return (
    <div ref={box} className="relative">
      {/* The protocol over the box, on the ground above the cable; the box holds the choice alone. */}
      <span id={`${panel}-protocol`} className="absolute bottom-full left-1/2 mb-2 -translate-x-1/2 font-mono text-label whitespace-nowrap text-cyan uppercase">
        {label}
      </span>
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-controls={panel}
        aria-labelledby={`${panel}-protocol ${panel}-value`}
        className="flex items-center gap-2.5 border border-cyan bg-ground px-4 py-2.5 font-mono text-label text-text hover:bg-plate focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-acid"
        onClick={() => setOpen(!open)}
      >
        <svg viewBox="0 0 12 14" className="h-3.5 w-3 text-acid" aria-hidden="true">
          <path d="M3 6V4a3 3 0 0 1 6 0v2" fill="none" stroke="currentColor" strokeWidth="1.6" />
          <path d="M1 6h10v8H1Z" fill="currentColor" />
        </svg>
        <span id={`${panel}-value`}>{choices[0].value}</span>
        <svg viewBox="0 0 10 6" className={`h-1.5 w-2.5 text-cyan transition-transform still:transition-none ${open ? "rotate-180" : ""}`} aria-hidden="true">
          <path d="M0 0h10L5 6Z" fill="currentColor" />
        </svg>
      </button>
      {open && (
        <div
          id={panel}
          className="absolute top-full left-1/2 z-20 mt-2 w-80 max-w-[calc(100vw-3rem)] -translate-x-1/2 space-y-4 border border-cyan bg-ground p-4"
        >
          {choices.map(({ field, options, value }) => (
            <div key={field.key} role="radiogroup" aria-labelledby={`${panel}-${field.key}`} className="space-y-1">
              <p id={`${panel}-${field.key}`} className="pb-1 font-mono text-label uppercase text-text-muted">
                {pieceText(t, field.label)}
              </p>
              {options.map((each) => (
                <label key={each} className={option}>
                  <input
                    type="radio"
                    className="sr-only"
                    name={`${panel}-${field.key}`}
                    checked={value === each}
                    onChange={() => onPick(field.key, each)}
                    onKeyDown={(event) => {
                      arrowed.current = event.key.startsWith("Arrow");
                      if (event.key === "Enter") {
                        event.preventDefault();
                        close();
                      }
                    }}
                    // Chromium sends no click for Space on the choice already set.
                    onKeyUp={(event) => {
                      if (event.key === " ") {
                        close();
                      }
                    }}
                    onClick={() => {
                      if (!arrowed.current) {
                        close();
                      }
                      arrowed.current = false;
                    }}
                  />
                  {each}
                  {field.protection?.[each] && <ProtectionMeter level={field.protection[each]} />}
                </label>
              ))}
            </div>
          ))}
          <p role="status" className={`text-label ${noneOffered ? "text-hot" : "text-text-dim"}`}>
            {state}
          </p>
        </div>
      )}
    </div>
  );
}
