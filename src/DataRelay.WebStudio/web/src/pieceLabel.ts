import { isKey, type Translate } from "./i18n/core";

// A piece, or a field of its section, as the server names it to a person:
// by its label, the key of its text. A label the page has no text for is
// shown as it comes, so a piece the page does not know still reads as
// something.
export function pieceText(t: Translate, label: string): string {
  return isKey(label) ? t(label) : label;
}
