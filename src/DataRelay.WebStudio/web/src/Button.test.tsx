import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Button } from "./Button";

// Every module of the page, as text, to find who draws a button's look itself.
const sources = import.meta.glob<string>(["./**/*.tsx", "!./**/*.test.tsx"], { query: "?raw", import: "default", eager: true });

describe("a button", () => {
  // A button shows a sign beside its word, and its name stays the word alone. Risk: a
  // person who cannot read the page's language has nothing to go by, or a screen reader
  // says a drawing.
  it("shows its sign and is named by its word", () => {
    render(
      <Button type="button" look="secondary" sign="settings">
        Settings
      </Button>,
    );

    const button = screen.getByRole("button", { name: "Settings" });
    expect(button.textContent).toBe("Settings");
    expect(button.querySelector("svg[aria-hidden='true']")).not.toBeNull();
  });

  // The buttons' looks are used by Button, which asks for a sign, and by the file picker,
  // whose button is a label with a sign of its own; no other module takes them. Risk: a
  // new button drawn by hand, with a word and no sign.
  it("is the only way to a button's look, but for the file picker", () => {
    const users = Object.entries(sources)
      .filter(
        ([, text]) =>
          /import \{[^}]*\b(primary|secondary|danger|addButton)\b[^}]*\} from "\.\.?\/ui"/.test(text) || /button-(primary|secondary|danger)/.test(text),
      )
      .map(([path]) => path);

    expect(users.sort()).toEqual(["./Button.tsx", "./FilePicker.tsx"]);
  });
});
