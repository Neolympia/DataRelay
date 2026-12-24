import { fireEvent, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { show } from "./testing";
import { useConfirm } from "./useConfirm";

function Asker({ yes }: { yes: () => void }) {
  const [ask, asking] = useConfirm();
  return (
    <>
      <button type="button" onClick={() => ask({ title: "Remove step 2?", consequence: "It goes with its tags.", confirm: "Remove", sign: "remove" }, yes)}>
        Ask
      </button>
      {asking}
    </>
  );
}

describe("useConfirm", () => {
  // Rule: a change asked about in a window happens only on its confirming
  // button, never on asking and never on Cancel, and the window closes either
  // way. Risk: a step or an account lost on the press that only meant to ask,
  // or a window that stays over the page after it was answered.
  it("does the change only once it is confirmed", () => {
    const yes = vi.fn();
    show(<Asker yes={yes} />);

    fireEvent.click(screen.getByRole("button", { name: "Ask" }));
    expect(screen.getByRole("heading", { name: "Remove step 2?" })).toBeTruthy();
    expect(yes).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(screen.queryByRole("heading", { name: "Remove step 2?" })).toBeNull();
    expect(yes).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole("button", { name: "Ask" }));
    fireEvent.click(screen.getByRole("button", { name: "Remove" }));
    expect(yes).toHaveBeenCalledOnce();
    expect(screen.queryByRole("heading", { name: "Remove step 2?" })).toBeNull();
  });
});
