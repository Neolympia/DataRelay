import { act, fireEvent, screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Modal } from "./Modal";
import { show } from "./testing";

// A dialog closes when the browser asks it to (Escape) or with a click on the
// backdrop, never with a press that belongs to its panel. Risk: a draft thrown
// away by a click meant for a field, or a dialog that only the mouse can leave.
describe("Modal", () => {
  function open() {
    const onClose = vi.fn();
    const { unmount } = show(
      <Modal onClose={onClose} className="" labelledBy="title">
        <h2 id="title">Title</h2>
        <input aria-label="Cell" />
        <input aria-label="Start" data-autofocus />
      </Modal>,
    );
    const dialog = screen.getByRole("dialog", { name: "Title" });
    const backdrop = dialog.firstElementChild!;
    return { onClose, unmount, dialog, backdrop, panel: backdrop.firstElementChild!, cell: screen.getByRole("textbox", { name: "Cell" }) };
  }

  // The browser's request to close - Escape, as a cancel event - closes the
  // dialog through its owner and is not left to close it by itself, so the
  // page never keeps a dialog it believes open. Risk: a dialog a keyboard user
  // cannot leave, or one closed behind the page's back.
  it("closes when the browser asks it to", () => {
    const { onClose, dialog } = open();
    const cancel = new Event("cancel", { cancelable: true });
    act(() => void dialog.dispatchEvent(cancel));
    expect(onClose).toHaveBeenCalledOnce();
    expect(cancel.defaultPrevented).toBe(true);
  });

  // A dialog opens as the browser's modal one, on the field marked to start
  // on, and is closed before it leaves the page, which is what gives the
  // focus back. Risk: a dialog whose page underneath stays reachable, which
  // starts nowhere, or after which the focus is lost.
  it("opens modal on its starting field and closes when it goes", () => {
    const showModal = vi.spyOn(HTMLDialogElement.prototype, "showModal");
    const close = vi.spyOn(HTMLDialogElement.prototype, "close");
    try {
      const { unmount } = open();
      expect(showModal).toHaveBeenCalledOnce();
      expect(document.activeElement).toBe(screen.getByRole("textbox", { name: "Start" }));
      expect(close).not.toHaveBeenCalled();
      unmount();
      expect(close).toHaveBeenCalledOnce();
    } finally {
      showModal.mockRestore();
      close.mockRestore();
    }
  });

  // A click on the panel or on a field inside it leaves the dialog open; a
  // click on the backdrop closes it. Risk: a draft lost to a click meant for
  // a field.
  it("closes on a click outside the panel, never inside", async () => {
    const { onClose, panel, backdrop, cell } = open();
    const user = userEvent.setup();
    await user.click(cell);
    await user.click(panel);
    expect(onClose).not.toHaveBeenCalled();
    await user.click(backdrop);
    expect(onClose).toHaveBeenCalledOnce();
  });

  // A press that begins inside the panel and is let go over the backdrop, as
  // when selecting a cell's text past the edge, is no click outside: the
  // browser sends its click to the backdrop, and the dialog stays. Risk: a
  // whole draft thrown away with a text selection.
  it("stays open when the press began inside", () => {
    const { onClose, backdrop, cell } = open();
    fireEvent.mouseDown(cell);
    fireEvent.click(backdrop);
    expect(onClose).not.toHaveBeenCalled();
  });
});
