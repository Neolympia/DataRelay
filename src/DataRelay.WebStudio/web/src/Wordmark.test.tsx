import { describe, expect, it } from "vitest";
import { show } from "./testing";
import { Wordmark, WordmarkLarge } from "./Wordmark";

// The element that draws the product's name, whichever its tag.
function drawn(container: HTMLElement) {
  const element = [...container.querySelectorAll<HTMLElement>("span, p")].find((candidate) => candidate.textContent === "DATA/RELAY");
  if (element === undefined) {
    throw new Error("The name is not drawn.");
  }
  return element;
}

describe("Wordmark and a browser's translator", () => {
  // The product's name, in the top bar and drawn large beside the sign-in,
  // is marked never to be translated: it is a name, the same in every
  // language. Risk: "DATA/RELAY" turned into Italian words by Chrome's
  // translator, as it was.
  it.each([
    ["in the top bar", <Wordmark as="p" />],
    ["beside the sign-in", <WordmarkLarge />],
  ])("leaves the name %s as it is", (_, mark) => {
    const { container } = show(mark);
    expect(drawn(container).closest('[translate="no"]')).not.toBeNull();
  });
});
