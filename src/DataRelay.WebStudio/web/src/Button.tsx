import type { ComponentProps } from "react";
import { Glyph, type GlyphName } from "./Glyph";
import { addButton, danger, primary, secondary } from "./ui";

const looks = { primary, secondary, danger, add: addButton };

export type ButtonLook = keyof typeof looks;

type Props = Omit<ComponentProps<"button">, "type"> & {
  type: "button" | "submit";
  look: ButtonLook;
  sign: GlyphName;
};

// A button that says what it does: its sign, then its word. The sign is asked for, so
// nobody who cannot read the page's language is left with a button that is only a word;
// the word always stays, since a sign alone is a guess.
export function Button({ look, sign, className = "", children, ...rest }: Props) {
  return (
    <button {...rest} className={`${looks[look]} ${className}`}>
      <Glyph name={sign} className="h-4 w-4" />
      {children}
    </button>
  );
}
