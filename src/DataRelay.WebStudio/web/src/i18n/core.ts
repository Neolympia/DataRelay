// The translations without React: which languages there are, which one to
// start in, and how a text is filled in. Kept apart so it can be tested on
// its own.
import en, { type Key, type Message, type Messages } from "./en";

// Each language under its own name, so a reader who cannot read the current
// one still finds theirs, and in ISO code order, which favours none of them.
export const languages = [
  { code: "de", name: "Deutsch" },
  { code: "en", name: "English" },
  { code: "es", name: "Español" },
  { code: "it", name: "Italiano" },
  { code: "ja", name: "日本語" },
  { code: "zh", name: "中文" },
] as const;

export type Language = (typeof languages)[number]["code"];

// A language and the texts it is written with, loaded together so the page
// never shows one language's texts under another's rules for numbers.
export type Catalogue = { language: Language; messages: Messages };

// English is the reference every other language is checked against, and the
// one a page starts in when its own cannot be loaded: it travels in the page.
export const english: Catalogue = { language: "en", messages: en };

// The others are files of their own, loaded when chosen: a page carries one
// language, not six.
const others: Record<Exclude<Language, "en">, () => Promise<{ default: Messages }>> = {
  de: () => import("./de"),
  es: () => import("./es"),
  it: () => import("./it"),
  ja: () => import("./ja"),
  zh: () => import("./zh"),
};

export async function loadCatalogue(language: Language): Promise<Catalogue> {
  if (language === "en") {
    return english;
  }
  const { default: messages } = await others[language]();
  return { language, messages };
}

// Only a code on the list: a lookup by name would also say yes to
// "constructor" and every other name an object inherits.
export function isLanguage(value: unknown): value is Language {
  return languages.some((candidate) => candidate.code === value);
}

export function isKey(value: unknown): value is Key {
  return typeof value === "string" && Object.hasOwn(en, value);
}

// A choice made on this browser wins; otherwise the browser's own
// preferences, the first one we speak; otherwise English. Traditional
// Chinese readers get simplified, the only Chinese there is.
export function pickLanguage(saved: string | null, preferred: readonly string[]): Language {
  if (isLanguage(saved)) {
    return saved;
  }

  for (const tag of preferred) {
    const base = tag.toLowerCase().split("-")[0];
    if (isLanguage(base)) {
      return base;
    }
  }

  return "en";
}

export type Values = Record<string, string | number>;

// A text of the page in the language chosen, as `t` gives it.
export type Translate = (key: Key, values?: Values) => string;

// The text split at its gaps, each gap filled with the value given for it:
// a number written as the language writes numbers, anything else kept as it
// is, so a value that is not text, such as a name marked never to be
// translated, can stand inside a sentence. A gap with no value stays as it is.
function fill<Part>(language: Language, message: Message, values: Record<string, string | number | Part> = {}): (string | number | Part)[] {
  let text: string;
  if (typeof message === "string") {
    text = message;
  } else {
    const count = Number(values.count ?? 0);
    text = message[new Intl.PluralRules(language).select(count)] ?? message.other;
  }

  const numbers = new Intl.NumberFormat(language);
  // Split on a capturing pattern: the texts between the gaps at even places, the gaps' names at odd ones.
  return text.split(/\{(\w+)\}/).map((piece, index) => {
    if (index % 2 === 0) {
      return piece;
    }
    const value = values[piece];
    if (value === undefined) {
      return `{${piece}}`;
    }
    return typeof value === "number" ? numbers.format(value) : value;
  });
}

// The text for a key in a language, with its gaps filled; a key the
// language lacks falls back to English, which the build makes impossible
// but costs nothing to guard.
export function translate({ language, messages }: Catalogue, key: Key, values?: Values): string {
  return fill(language, messages[key] ?? en[key], values).join("");
}

// The same text as its parts, for a sentence holding a value that is not text.
export function translateParts<Part>({ language, messages }: Catalogue, key: Key, values: Record<string, string | number | Part>): (string | number | Part)[] {
  return fill(language, messages[key] ?? en[key], values);
}
