import { screen } from "@testing-library/react";
import { expect, it, vi } from "vitest";
import { PageFault } from "./PageFault";
import { show } from "./testing";

function Broken(): never {
  throw new Error("cannot read 'name' of undefined");
}

// An error thrown while the page draws replaces it with a screen that says
// the page stopped while DataRelay did not, shows the error's own words and
// offers to load the page again. Risk: a blank page, which reads as
// DataRelay down, with nothing to report and no way on but to guess.
it("shows what stopped the page and offers to load it again", () => {
  vi.spyOn(console, "error").mockImplementation(() => {});
  show(
    <PageFault>
      <Broken />
    </PageFault>,
  );

  expect(screen.getByRole("heading", { name: "Page error" })).toBeTruthy();
  expect(screen.getByText(/DataRelay and its transactions are not affected/)).toBeTruthy();
  expect(screen.getByText("cannot read 'name' of undefined")).toBeTruthy();
  expect(screen.getByRole("button", { name: "Reload the page" })).toBeTruthy();
});
