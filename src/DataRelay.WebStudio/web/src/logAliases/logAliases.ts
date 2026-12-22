import { send, type Outcome } from "../access";

// LogTranslator.Translated on the server: the text with each known alias
// followed by its value, and how many aliases were told back.
export type Translated = {
  text: string;
  toldBack: number;
};

export function translateLogs(text: string): Promise<Outcome<Translated>> {
  return send("/api/aliases/translate", { text });
}
