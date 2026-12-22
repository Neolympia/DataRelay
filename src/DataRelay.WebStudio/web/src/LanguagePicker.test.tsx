import { screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { LanguagePicker } from "./LanguagePicker";
import { show } from "./testing";

// Whether a browser's translator leaves an element alone: it does inside an
// element marked translate="no".
function untranslated(element: HTMLElement) {
  return element.closest('[translate="no"]') !== null;
}

describe("LanguagePicker and a browser's translator", () => {
  // The code in the top bar's chip is marked never to be translated, since
  // it is a code, not a word. Risk: a translator turning "IT" into "esso",
  // the Italian for the English pronoun "it", as Chrome did.
  it("leaves the code in the top bar as it is", () => {
    show(<LanguagePicker compact />);
    const button = screen.getByRole("button", { name: /^Language: English/ });
    expect(untranslated(within(button).getByText("en"))).toBe(true);
  });

  // Every language in the menu, and the one on the large button, is marked
  // never to be translated: each is named in its own language so that its
  // reader finds it. Risk: "Deutsch" shown as "Tedesco" to the German who
  // looks for it, as Chrome did once the page had been translated.
  it("leaves every language's name as it is", async () => {
    show(<LanguagePicker />);
    const button = screen.getByRole("button", { name: /^Language: English/ });
    expect(untranslated(within(button).getByText("English"))).toBe(true);

    await userEvent.click(button);
    const options = screen.getAllByRole("option");
    expect(options).toHaveLength(6);
    for (const option of options) {
      expect(untranslated(option)).toBe(true);
    }
  });
});
