import { useCallback, useId, useRef, useState, type ReactNode } from "react";
import { Chevron } from "./Chevron";
import { Glyph, type GlyphName } from "./Glyph";
import { forcedSelection } from "./ui";
import { useDismiss } from "./useDismiss";

// What it does carries a sign, as a button does; a page of the studio is a place and has none.
export type MenuItem = { key: string; label: string; sign?: GlyphName; current: boolean; onSelect: () => void };

type Props = {
  // What the button shows, and its whole name, which holds what it shows.
  shown: ReactNode;
  name: string;
  // Whether one of its items is the page shown, so the button is lit as a current tab.
  current: boolean;
  // A line over the items that is only read.
  head?: ReactNode;
  items: MenuItem[];
  align: "left" | "right";
};

// A button of the top bar that opens a short list under it: the person's own page and the
// way out, or on a phone the studio's pages. A disclosure rather than an ARIA menu, so
// each item stays a plain button reached with Tab and found by its text; Escape, a click
// elsewhere or the focus leaving closes it.
export function HeaderMenu({ shown, name, current, head, items, align }: Props) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const id = useId();

  const dismiss = useCallback((refocus: boolean) => {
    setOpen(false);
    if (refocus) {
      button.current?.focus();
    }
  }, []);
  useDismiss(open, root, dismiss);

  return (
    <div
      ref={root}
      className="relative flex min-w-0"
      onBlur={(event) => {
        if (!root.current?.contains(event.relatedTarget)) {
          setOpen(false);
        }
      }}
    >
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-controls={id}
        aria-label={name}
        onClick={() => setOpen(!open)}
        className={`flex min-h-11 min-w-0 items-center gap-2 uppercase transition-colors ${current ? "text-acid" : "hover:text-text"}`}
      >
        {shown}
        <Chevron open={open} />
      </button>
      {open && (
        <ul
          id={id}
          className={`absolute top-full z-30 mt-2 min-w-52 border border-line-strong bg-plate p-1.5 font-sans normal-case ${align === "right" ? "right-0" : "left-0"}`}
        >
          {head}
          {items.map((item) => (
            <li key={item.key}>
              <button
                type="button"
                aria-current={item.current ? "page" : undefined}
                onClick={() => {
                  setOpen(false);
                  button.current?.focus();
                  item.onSelect();
                }}
                className={`flex min-h-11 w-full items-center gap-2 whitespace-nowrap px-3 text-left text-row transition-colors ${
                  item.current ? `font-semibold text-acid ${forcedSelection}` : "text-text hover:bg-plate-raised"
                }`}
              >
                {item.sign && <Glyph name={item.sign} className="h-4 w-4" />}
                {item.label}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
