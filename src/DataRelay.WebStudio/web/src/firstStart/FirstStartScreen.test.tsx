import { act, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { show } from "../testing";
import { FirstStartScreen } from "./FirstStartScreen";

afterEach(() => {
  vi.useRealTimers();
});

describe("FirstStartScreen", () => {
  // Rule: with stations and no accounts the page offers neither a new
  // installation nor a restore, names the command that makes the first account,
  // and asks again until one is there. Risk: a password typed into a form that is
  // always refused, or a page that has to be reloaded once the account exists.
  it("sends to the terminal when the accounts are missing", () => {
    vi.useFakeTimers();
    const onDone = vi.fn();
    show(<FirstStartScreen restarting={false} accountsMissing keyPasswordsOffered={false} onDone={onDone} />);

    screen.getByRole("heading", { name: "Accounts missing" });
    screen.getByText("DataRelay setup");
    expect(screen.queryByRole("button", { name: /New installation|Restore/ })).toBeNull();
    act(() => {
      vi.advanceTimersByTime(3000);
    });
    expect(onDone).toHaveBeenCalledOnce();
  });
});
