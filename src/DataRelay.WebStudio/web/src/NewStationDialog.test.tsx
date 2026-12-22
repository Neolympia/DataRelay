import { screen, waitFor, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { Catalog } from "./catalog";
import { NewStationDialog } from "./NewStationDialog";
import { json, serve, show } from "./testing";

// A catalog with one controller and the one protocol that reaches it, named
// as no piece is.
const catalog: Catalog = {
  controllers: [{ name: "KindA", label: "Kind A", page: false, types: [] }],
  protocols: [
    {
      name: "wire",
      label: "Wire",
      path: "plc.wire",
      controllers: ["KindA"],
      mostArrayElements: 1000,
      overclockIntervals: [],
      findsLength: false,
      keepsCertificates: false,
      address: { key: "endpoint", path: "plc.wire.endpoint", label: "Address", hint: null, choices: [], unset: "", protection: null },
      fields: [
        {
          key: "guard",
          path: "plc.wire.guard",
          label: "Guard",
          hint: null,
          choices: ["Strong", "Middle", "Weak"],
          unset: "None",
          protection: { Strong: "Highest", Middle: "High", Weak: "Standard" },
        },
      ],
      advised: { guard: "Middle" },
    },
  ],
  providers: [],
  probes: [],
};

// The dialog with a station entered by hand, its name and address typed;
// the PLC there answers the knock as given.
async function enterByHand(answer: unknown, address: string) {
  const fetch = serve({
    "GET /api/catalog": () => json(catalog),
    "GET /api/search": () => json({ search: null }),
    "POST /api/search": () => json({ began: true }),
    "POST /api/search/knock": () => json({ answer }),
    "POST /api/stations": () => json({ id: "press-4" }, 201),
  });
  const onCreated = vi.fn();
  show(<NewStationDialog onCreated={onCreated} onClose={() => {}} />);
  const user = userEvent.setup();
  await user.click(screen.getByRole("button", { name: "Manual entry" }));
  await user.type(screen.getByRole("textbox", { name: "Station name" }), "Press 4");
  await user.type(await screen.findByRole("textbox", { name: "Address" }), address);
  // What the dialog sent to a path, as it sent it.
  const sent = (path: string): unknown =>
    JSON.parse(fetch.mock.calls.find(([called, init]) => called === path && init?.method === "POST")?.[1]?.body as string);
  return { fetch, onCreated, user, sent };
}

describe("NewStationDialog", () => {
  // Entered by hand, a station is created with Enter from its last field,
  // with the name, the address and the controller the dialog shows, and the
  // link's choices as the protocol advises when the PLC does not answer; the
  // dialog hands on the id the studio gave it. Risk: a form only the mouse
  // can send, or a station made for another controller than the one shown.
  it("creates the station with Enter", async () => {
    const { onCreated, sent } = await enterByHand(null, "10.0.5.12{Enter}");

    await waitFor(() => expect(onCreated).toHaveBeenCalledWith("press-4"));
    expect(sent("/api/stations")).toEqual({ name: "Press 4", endpoint: "10.0.5.12", controller: "KindA", fields: { guard: "Middle" } });
  });

  // Entered by hand, the PLC is asked what it offers once its address is
  // typed; the protocol on the cable opens those choices alone, each with
  // how well it protects the link, the strongest set, and closes once one is
  // picked, which is the one the station is made with. Risk: a station made
  // with a choice its PLC refuses, or a choice shown without how safe it is.
  it("offers the link's choices the PLC offers", async () => {
    const { onCreated, user, sent } = await enterByHand(
      { protocol: "wire", address: "10.0.5.12", port: 1, offered: { guard: ["Middle", "Weak"] } },
      "10.0.5.12",
    );
    await user.click(await screen.findByRole("button", { name: /Wire/ }));

    expect(await screen.findByText("Offered by the PLC.")).toBeTruthy();
    const guard = screen.getByRole("radiogroup", { name: "Guard" });
    expect(
      within(guard)
        .getAllByRole("radio")
        .map((each) => each.parentElement?.textContent),
    ).toEqual(["MiddleHigh", "WeakStandard"]);
    expect(within(guard).getByRole("radio", { name: /Middle/ })).toHaveProperty("checked", true);
    await user.click(within(guard).getByRole("radio", { name: /Weak/ }));
    expect(screen.queryByRole("radiogroup", { name: "Guard" })).toBeNull();
    await user.click(screen.getByRole("button", { name: "Create" }));

    await waitFor(() => expect(onCreated).toHaveBeenCalled());
    expect(sent("/api/search/knock")).toEqual({ protocol: "wire", address: "10.0.5.12" });
    expect((sent("/api/stations") as { fields: unknown }).fields).toEqual({ guard: "Weak" });
  });

  // A PLC that does not answer leaves every choice, and one that offers none
  // of them leaves every choice too, each said in words; a click elsewhere
  // closes the list. Risk: a person who takes a guess for what the PLC
  // offers, or a list that can be left only by picking.
  it.each([
    [null, "The PLC did not answer: every choice is shown."],
    [{ protocol: "wire", address: "10.0.5.12", port: 1, offered: { guard: [] } }, "The PLC offers none of these: a station could not connect to it."],
  ])("says what the PLC told of its choices", async (answer, said) => {
    const { user } = await enterByHand(answer, "10.0.5.12");
    await user.click(await screen.findByRole("button", { name: /Wire/ }));

    expect(await screen.findByText(said)).toBeTruthy();
    expect(within(screen.getByRole("radiogroup", { name: "Guard" })).getAllByRole("radio")).toHaveLength(3);
    await user.click(screen.getByRole("textbox", { name: "Station name" }));
    expect(screen.queryByRole("radiogroup", { name: "Guard" })).toBeNull();
  });
});
