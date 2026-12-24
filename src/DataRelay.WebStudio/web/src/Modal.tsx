import { useLayoutEffect, useRef, type FormEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";

type Props = {
  onClose: () => void;
  // The panel's own look; the backdrop is the same for every dialog.
  className: string;
  // The id of the dialog's title, which names it to a screen reader.
  labelledBy: string;
  // A dialog that is a form submits as one, Enter included.
  onSubmit?: (event: FormEvent) => void;
  children: ReactNode;
};

// A dialog over the page, the browser's own modal one: the focus moves in, Tab
// stays inside, the page underneath cannot be reached, and the focus goes back
// where it was once the dialog closes. Escape or a click outside the panel
// closes it, a click inside does not. A press that starts inside - selecting
// the text of a cell and letting go past the edge - is not a click outside, or
// a whole draft would be thrown away with it.
// The field to start on is marked data-autofocus: React's autoFocus runs
// while the dialog is still closed, when nothing inside it can take the focus.
// It stands in the page's body, outside whatever opened it: inside a troubled
// station's pink head it would take the head's near-black buttons, unseen on
// the window's own ground.
export function Modal({ onClose, className, labelledBy, onSubmit, children }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const pressedOutside = useRef(false);

  // Closed before it leaves the page, so the browser gives the focus back.
  useLayoutEffect(() => {
    const shown = dialog.current!;
    shown.showModal();
    shown.querySelector<HTMLElement>("[data-autofocus]")?.focus();
    return () => shown.close();
  }, []);

  return createPortal(
    <dialog
      ref={dialog}
      aria-labelledby={labelledBy}
      className="m-0 size-full max-h-none max-w-none bg-transparent p-0 text-text backdrop:bg-transparent"
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
    >
      {/* The backdrop, a box of the layout: Escape gives the keyboard the close a click on it gives the mouse. */}
      <div
        role="presentation"
        className="flex size-full items-center justify-center bg-ground/85 p-4"
        onMouseDown={(event) => {
          pressedOutside.current = event.target === event.currentTarget;
        }}
        onClick={(event) => {
          // A click inside a dialog is the dialog's alone, never the page's underneath.
          event.stopPropagation();
          if (pressedOutside.current && event.target === event.currentTarget) {
            onClose();
          }
        }}
      >
        {onSubmit ? (
          <form className={className} onSubmit={onSubmit}>
            {children}
          </form>
        ) : (
          <div className={className}>{children}</div>
        )}
      </div>
    </dialog>,
    document.body,
  );
}
