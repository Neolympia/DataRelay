import { fireEvent, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { ControllerPage } from "../../../../DataRelay.Engine/Pieces/ControllerPage";
import { show } from "../testing";
import { FileImport } from "./FileImport";
import { noPieces, PiecesContext } from "./pieces";

describe("FileImport", () => {
  // Rule: a file read whole whose parts then cannot be gone through is refused
  // in words, with nothing to add, and the page stays. Tried with a controller's
  // script that fails there. Risk: a file somebody handed over taking down the
  // editor, and the program not saved yet with it.
  it("refuses a file whose parts cannot be gone through", async () => {
    const page: ControllerPage = {
      lastMember: () => null,
      import: {
        accept: ".db",
        read: () => ({
          parts: ["W"],
          rows: () => {
            throw new RangeError("Its types nest too deep.");
          },
        }),
      },
    };
    const onChange = vi.fn();
    show(
      <PiecesContext value={{ ...noPieces, types: [], page }}>
        <FileImport writing={false} room={10} rows={[]} row={() => ({})} onChange={onChange} />
      </PiecesContext>,
    );

    fireEvent.change(screen.getByLabelText("File to import"), { target: { files: [new File(["x"], "w.db")] } });

    expect((await screen.findByRole("alert")).textContent).toContain("The file could not be read.");
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Add rows" }).disabled).toBe(true);
    expect(onChange).not.toHaveBeenCalled();
  });
});
