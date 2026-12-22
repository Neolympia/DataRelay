import { act, fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { english, type Catalogue, type Language } from "./core";
import { I18nProvider, useI18n } from "./index";

// Each language's file arrives when the test says, so their order can be set.
const arrivals = vi.hoisted(() => new Map<string, (catalogue: Catalogue) => void>());
vi.mock("./core", async (actual) => ({
  ...(await actual<typeof import("./core")>()),
  loadCatalogue: (language: Language) => new Promise<Catalogue>((resolve) => arrivals.set(language, resolve)),
}));

function Shown() {
  const { language, setLanguage } = useI18n();
  return (
    <>
      <p>shown: {language}</p>
      <button onClick={() => void setLanguage("de")}>de</button>
      <button onClick={() => void setLanguage("it")}>it</button>
    </>
  );
}

describe("the language shown", () => {
  // The page ends on the last language chosen, whatever order the files of
  // the languages chosen arrive in. Risk: a slow file of an earlier choice
  // arriving last and replacing the language the reader settled on.
  it("is the last one chosen, whatever order the files arrive in", async () => {
    render(
      <I18nProvider>
        <Shown />
      </I18nProvider>,
    );
    fireEvent.click(screen.getByRole("button", { name: "de" }));
    fireEvent.click(screen.getByRole("button", { name: "it" }));
    await act(async () => {
      arrivals.get("it")!({ language: "it", messages: english.messages });
      await Promise.resolve();
    });
    await act(async () => {
      arrivals.get("de")!({ language: "de", messages: english.messages });
      await Promise.resolve();
    });
    expect(screen.getByText("shown: it")).toBeTruthy();
  });
});
