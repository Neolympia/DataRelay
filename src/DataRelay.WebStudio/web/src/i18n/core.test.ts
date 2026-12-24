import { describe, expect, it } from "vitest";
import en from "./en";
import { english, isKey, isLanguage, languages, loadCatalogue, pickLanguage, translate, translateParts } from "./core";

const [german, italian, japanese] = await Promise.all([loadCatalogue("de"), loadCatalogue("it"), loadCatalogue("ja")]);

describe("translateParts", () => {
  // A value that is not text stays itself, in the place its language's
  // sentence gives its gap, and the rest of the sentence is the same text
  // translate gives. Risk: a station's name marked never to be translated
  // flattened back to text, or put where another language does not put it.
  it("keeps a value that is not text in its gap", () => {
    const name = { given: "Linea1" };
    const parts = translateParts(italian, "apply.title", { name });
    expect(parts.filter((part) => part === name)).toHaveLength(1);
    expect(parts.map((part) => (typeof part === "string" ? part : "Linea1")).join("")).toBe(translate(italian, "apply.title", { name: "Linea1" }));
  });
});

describe("translate", () => {
  // A text's {name} gaps are replaced by the values given for them. Risk: a
  // message shown to the operator with raw placeholders instead of the number
  // or name it should hold.
  it("fills the gaps of a text", () => {
    expect(translate(italian, "access.passwordTooShort", { min: 12 })).toBe("La password deve avere almeno 12 caratteri.");
  });

  // A count picks the form its language uses for that number, and a language
  // with one form keeps it. Risk: "1 stazioni richiedono" on the operator's page.
  it("follows each language's counting rules", () => {
    expect(translate(italian, "dashboard.needAttention", { count: 1 })).toBe("richiede attenzione");
    expect(translate(italian, "dashboard.needAttention", { count: 2 })).toBe("richiedono attenzione");
    expect(translate(italian, "dashboard.connected", { count: 1 })).toBe("connessa");
    expect(translate(english, "tile.failures", { count: 1 })).toBe("1 failed run");
    expect(translate(japanese, "tile.failures", { count: 1 })).toBe("失敗した実行 1 件");
  });

  // A number placed in a text is formatted by the chosen language's own
  // rules, such as its thousands separator. Risk: figures that read
  // ambiguously, like 1,234 taken for 1.234.
  it("writes numbers the way the language does", () => {
    expect(translate(german, "tile.failures", { count: 1234 })).toBe("1.234 fehlgeschlagene Ausführungen");
  });

  // A {name} gap with no value given stays visible as written instead of
  // becoming blank or "undefined". Risk: a message that silently loses a
  // word, hiding the missing value from whoever reads the page.
  it("leaves a gap it has no value for visible rather than blank", () => {
    expect(translate(english, "access.passwordTooShort")).toContain("{min}");
  });
});

// TypeScript already stops the build over a missing key; this also catches
// a text left empty or a placeholder dropped in translation.
describe("every language", async () => {
  const catalogues = await Promise.all(languages.map(({ code }) => loadCatalogue(code)));

  // Every language keeps every {placeholder} that the English text has, and
  // none of its texts is empty. Risk: a message in some language that loses
  // the value it reports, or shows nothing at all.
  it.each(catalogues.map((catalogue) => [catalogue.language, catalogue.messages] as const))("%s keeps every placeholder English has", (_, messages) => {
    for (const [key, english] of Object.entries(en)) {
      const text = JSON.stringify(messages[key as keyof typeof en]);
      expect(text.length, key).toBeGreaterThan(2);
      for (const placeholder of JSON.stringify(english).match(/\{\w+\}/g) ?? []) {
        expect(text, `${key} lacks ${placeholder}`).toContain(placeholder);
      }
    }
  });

  // The languages on offer are listed in ISO code order, and each one loads
  // texts of its own, never another language's nor the English fallback.
  // Risk: a language offered with no texts, or one that shows another's.
  it("is listed under its own name, in ISO code order, and loads its own texts", () => {
    expect(languages.map((language) => language.code)).toEqual(["de", "en", "es", "it", "ja", "zh"]);
    expect(catalogues.map((catalogue) => catalogue.language)).toEqual(languages.map((language) => language.code));
    expect(new Set(catalogues.map((catalogue) => catalogue.messages["language.label"])).size).toBe(languages.length);
  });
});

describe("pickLanguage", () => {
  // A language chosen on this browser wins over the browser's own
  // preferences. Risk: the page ignoring an explicit choice and switching
  // language on the next visit.
  it("prefers the choice made on this browser", () => {
    expect(pickLanguage("ja", ["de-DE"])).toBe("ja");
  });

  // With no saved choice, the first of the browser's preferred languages that
  // the studio speaks is used, regional variants included, and unknown ones
  // are skipped. Risk: a reader whose browser prefers a supported language
  // still gets English.
  it("otherwise takes the first of the browser's languages it speaks", () => {
    expect(pickLanguage(null, ["fr-FR", "de-AT", "it"])).toBe("de");
  });

  // Any Chinese variant, traditional or simplified, gets the Chinese
  // catalogue, the only one there is. Risk: a Chinese reader falling back to
  // English.
  it("gives Chinese readers of either script the simplified one", () => {
    expect(pickLanguage(null, ["zh-TW"])).toBe("zh");
  });

  // When nothing usable is saved or preferred, English is used, and a saved
  // language the studio does not have is ignored. Risk: a stale or foreign
  // stored value leaving the page with no language at all.
  it("falls back to English, and ignores a stored choice it does not know", () => {
    expect(pickLanguage("fr", ["fr-FR"])).toBe("en");
  });
});

// Every object carries names it inherits, such as "constructor"; a language
// or a key is only ever one the catalogues themselves hold.
describe("what counts as a language or a key", () => {
  // A language or a key is accepted only if a catalogue holds it as its own,
  // never because every object inherits the name. Risk: a stored value such
  // as "constructor" taken for a language, and the page failing to show any
  // text.
  it("is only what the catalogues hold, never what every object inherits", () => {
    expect(isLanguage("it")).toBe(true);
    expect(isLanguage("constructor")).toBe(false);
    expect(isKey("access.wrongCredentials")).toBe(true);
    expect(isKey("toString")).toBe(false);
    expect(pickLanguage("constructor", ["it-IT"])).toBe("it");
  });
});
