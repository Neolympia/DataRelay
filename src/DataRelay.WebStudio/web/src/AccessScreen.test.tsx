import { screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { AccessScreen } from "./AccessScreen";
import { show } from "./testing";

const forgot = { name: "Forgot your password?" };
const command = "DataRelay accounts recover <name>";

describe("AccessScreen", () => {
  // Rule: under the sign-in, a forgotten password opens who sets a new one and the command that
  // recovers an owner's, and closes again. Risk: the only owner, locked out, with nothing on the
  // page saying there is a way back in, starting the installation over.
  it("says what to do about a forgotten password", async () => {
    const user = userEvent.setup();
    show(<AccessScreen setup={false} onDone={() => {}} />);
    expect(screen.queryByText(command)).toBeNull();

    await user.click(screen.getByRole("button", forgot));
    screen.getByText(command);
    expect(screen.getByRole("button", forgot).getAttribute("aria-expanded")).toBe("true");

    await user.click(screen.getByRole("button", forgot));
    expect(screen.queryByText(command)).toBeNull();
  });

  // Rule: the first account's form says nothing of a forgotten password. Risk: a person making the
  // first account sent to recover one that does not exist.
  it("says nothing of it while the first account is made", () => {
    show(<AccessScreen setup onDone={() => {}} />);
    expect(screen.queryByRole("button", forgot)).toBeNull();
  });
});
