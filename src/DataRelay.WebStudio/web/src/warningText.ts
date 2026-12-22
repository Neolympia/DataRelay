import type { PlcWarning } from "./engine";
import { isKey, type Translate } from "./i18n";

// A session's warning in the reader's language. Its code is the key a piece
// of the server names; one the page has no text for is shown as the code,
// so a warning is never swallowed.
export function warningText(t: Translate, warning: PlcWarning): string {
  return isKey(warning.code) ? t(warning.code, warning.values) : warning.code;
}
