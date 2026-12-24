import { screen, waitFor, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { english, type Catalogue, type Language } from "./i18n/core";
import { LanguageChoice } from "./LanguageChoice";
import { show } from "./testing";

// Each language's file, as the test has it arrive or not.
const load = vi.hoisted(() => vi.fn<(language: Language) => Promise<Catalogue>>());
vi.mock("./i18n/core", async (original) => ({ ...(await original<typeof import("./i18n/core")>()), loadCatalogue: load }));

const pressed = () =>
  within(screen.getByRole("group", { name: "Language" }))
    .getAllByRole("button", { pressed: true })
    .map((button) => button.lang);

describe("LanguageChoice", () => {
  beforeEach(() => {
    load.mockReset();
    localStorage.clear();
  });

  // Every language is in sight, named in itself and never translated, the one shown told
  // from the others not by colour alone, and one click shows another and hands it on to be
  // kept with the account. Risk: a reader who cannot find their language, or whose choice
  // is gone at the next sign-in.
  it("shows every language and changes it with one click", async () => {
    load.mockImplementation((language) => Promise.resolve({ language, messages: english.messages }));
    const onChange = vi.fn();
    show(<LanguageChoice onChange={onChange} />);

    const names = ["Deutsch", "English", "Español", "Italiano", "日本語", "中文"];
    for (const name of names) {
      expect(screen.getByRole("button", { name }).closest('[translate="no"]')).not.toBeNull();
    }
    expect(pressed()).toEqual(["en"]);

    await userEvent.click(screen.getByRole("button", { name: "Italiano" }));
    await waitFor(() => expect(pressed()).toEqual(["it"]));
    expect(onChange).toHaveBeenCalledExactlyOnceWith("it");
  });

  // A language whose file does not arrive is said, the page stays in the one it shows, and
  // nothing is handed on to be kept. Risk: a click that looks ignored, or an account that
  // keeps a language its person never saw.
  it("says a language that does not load, and keeps none", async () => {
    load.mockRejectedValue(new Error("no answer"));
    const onChange = vi.fn();
    show(<LanguageChoice onChange={onChange} />);

    await userEvent.click(screen.getByRole("button", { name: "Deutsch" }));
    expect((await screen.findByRole("alert")).textContent).toBe("The language could not be loaded. Choose it again to retry.");
    expect(pressed()).toEqual(["en"]);
    expect(onChange).not.toHaveBeenCalled();
  });
});
