import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { GivenName, GivenNames } from "./GivenName";

describe("GivenName and a browser's translator", () => {
  // A name a person gave a station or a transaction is marked never to be
  // translated, while the stand-in of a thing not named yet, in the page's
  // own words, is left to translate. Risk: a transaction named "Store" shown
  // as "Negozio" by a translator, or a stand-in left in a language the
  // reader asked to have translated.
  it.each([
    [true, false],
    [false, true],
  ])("named %s: translated %s", (named, translated) => {
    render(
      <p>
        <GivenName name="Store" named={named} />
      </p>,
    );
    expect(screen.getByText("Store").closest('[translate="no"]') === null).toBe(translated);
  });

  // In a list of given names each name is marked never to be translated,
  // and the words between them are not, so they read in the reader's
  // language. Risk: "Linea1 and Press 4" left in English for an Italian
  // reader, or the names translated with the words.
  it("leaves each name of a list alone and the words between to translate", () => {
    render(
      <p>
        <GivenNames names={["Linea1", "Press 4"]} language="en" />
      </p>,
    );
    expect(screen.getByText("Linea1").closest('[translate="no"]')).not.toBeNull();
    expect(screen.getByText("Press 4").closest('[translate="no"]')).not.toBeNull();
    expect(screen.getByText(/and/).closest('[translate="no"]')).toBeNull();
  });
});
