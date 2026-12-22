import { screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { LockedScreen } from "./LockedScreen";
import { json, serve, show } from "./testing";

const locked = { shutForSeconds: null, codeLocation: "C:\\ProgramData\\DataRelay\\start-over-code.txt" };

describe("LockedScreen", () => {
  // Rule: unlocking from the page sends the code from the data folder with
  // the name and password, and cannot be sent before a code is typed; the
  // code is asked once, for unlocking and for a key copy alike. Risk: a page
  // whose every unlock the server refuses for want of the code.
  it("sends the code with the name and password", async () => {
    const user = userEvent.setup();
    const fetch = serve({ "POST /api/unlock": () => json({}) });
    show(<LockedScreen locked={locked} onDone={() => {}} />);

    await user.type(screen.getByLabelText("Name"), "Mario");
    await user.type(screen.getByLabelText("Password"), "Mario's own long password");
    expect(screen.getByRole("button", { name: "Unlock" })).toHaveProperty("disabled", true);
    expect(screen.getAllByLabelText("Code from the data folder")).toHaveLength(1);

    await user.type(screen.getByLabelText("Code from the data folder"), "ABCDE-FGHIJ");
    await user.click(screen.getByRole("button", { name: "Unlock" }));

    const sent = fetch.mock.calls.find(([path]) => path === "/api/unlock");
    expect(JSON.parse(sent?.[1]?.body as string)).toEqual({ code: "ABCDE-FGHIJ", name: "Mario", password: "Mario's own long password" });
  });
});
