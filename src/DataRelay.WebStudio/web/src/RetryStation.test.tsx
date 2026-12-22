import { screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { RetryStation } from "./RetryStation";
import { json, serve, show } from "./testing";

describe("RetryStation", () => {
  // The button asks the station running under that name, its name sent
  // escaped, to try to reach its PLC now, with no reason asked; a refusal is
  // said beside it in the reader's language. Risk: a click that asks another
  // station, or a refusal swallowed, leaving the person to wait without knowing.
  it("asks the station by its running name and says a refusal", async () => {
    const fetch = serve({
      "POST /api/online/Line%201/retry": () =>
        json({ id: null, errors: [{ path: "$", code: "config.edit.notRunning", message: "", values: { name: "Line 1" } }], warnings: [] }, 404),
    });
    show(<RetryStation name="Line 1" look="button button-secondary" />);

    await userEvent.setup().click(screen.getByRole("button", { name: "Retry now" }));

    expect(await screen.findByText("Station 'Line 1' is not running.")).toBeTruthy();
    const asked = fetch.mock.calls.find(([path]) => path === "/api/online/Line%201/retry");
    expect(asked?.[1]?.method).toBe("POST");
    expect(asked?.[1]?.body).toBeUndefined();
  });
});
