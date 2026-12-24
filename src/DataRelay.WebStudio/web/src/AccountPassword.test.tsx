import { screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { AccountPassword, accountPasswordReady } from "./AccountPassword";
import { emptyPair } from "./PasswordPair";
import { show } from "./testing";

function Form() {
  const [pair, setPair] = useState(emptyPair);
  return (
    <>
      <AccountPassword value={pair} onChange={setPair} />
      <button disabled={!accountPasswordReady(pair)}>Create</button>
    </>
  );
}

describe("AccountPassword", () => {
  // What is asked of an account's password is said before typing and ticked off once met,
  // and the password can be sent only when the server would take it: long enough, and the
  // same twice. Risk: a person who learns the rule from a refusal, or a password with a
  // typo that locks its owner out.
  it("ticks its rule off and is ready only once the server would take it", async () => {
    show(<Form />);
    const rule = () => screen.getByRole("listitem").textContent;
    const create = screen.getByRole<HTMLButtonElement>("button", { name: "Create" });
    const password = screen.getByLabelText("Password");
    const repeat = screen.getByLabelText("Repeat the password");
    expect(rule()).toBe("✗ At least 12 characters");

    await userEvent.type(password, "eleven char");
    await userEvent.type(repeat, "eleven char");
    expect(rule()).toBe("✗ At least 12 characters");
    expect(create.disabled).toBe(true);

    await userEvent.type(password, "s");
    expect(rule()).toBe("✓ At least 12 characters");
    expect(create.disabled).toBe(true);
    screen.getByText("The two passwords do not match.");

    await userEvent.type(repeat, "s");
    expect(create.disabled).toBe(false);
  });
});
