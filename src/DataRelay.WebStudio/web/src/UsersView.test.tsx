import { act, screen, waitFor, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { json, serve, show } from "./testing";
import type { OfferedRole } from "./roles";
import type { Account } from "./users";
import { UsersView } from "./UsersView";

const ada: Account = { name: "ada", role: "Observer", grants: [], service: false, managed: true, roles: ["Observer", "Operator"], keys: null, keySlot: null };
const line3: Account = { name: "line-3", role: "Observer", grants: [], service: true, managed: true, roles: ["Observer", "Operator"], keys: [], keySlot: null };
const offer: OfferedRole[] = [
  { role: "Observer", grants: ["TranslateLogs"], service: true },
  { role: "Operator", grants: ["TakeSnapshots", "ManageCertificates", "TranslateLogs"], service: true },
];

describe("UsersView", () => {
  // A person is created only with a name and the same password typed twice,
  // and the page says so as soon as the two differ. Risk: an account set
  // with a typing slip its owner can never sign in with.
  it("offers to create a person only with the password typed the same twice", async () => {
    serve({ "GET /api/users": () => json([]) });
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "New user" }));
    const window = screen.getByRole("dialog", { name: "New user" });
    const create = within(window).getByRole("button", { name: "Create" });

    await user.type(within(window).getByLabelText("Name"), "grace");
    await user.type(within(window).getByLabelText("Password"), "a long secret");
    await user.type(within(window).getByLabelText("Repeat the password"), "a long secreT");
    expect(within(window).getByText("The two passwords do not match.")).toBeTruthy();
    expect(create).toHaveProperty("disabled", true);

    await user.clear(within(window).getByLabelText("Repeat the password"));
    await user.type(within(window).getByLabelText("Repeat the password"), "a long secret");
    expect(within(window).queryByText("The two passwords do not match.")).toBeNull();
    expect(create).toHaveProperty("disabled", false);
  });

  // A list of accounts that cannot be read again stays as it was, instead of
  // showing an installation with nobody in it. Risk: a studio away for a
  // moment read as every account gone.
  it("keeps the list when it cannot be read again", async () => {
    let reads = 0;
    serve({
      "GET /api/users": () => (++reads === 1 ? json([ada]) : new Response("", { status: 503 })),
      "POST /api/users/services": () => new Response(""),
    });
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const user = userEvent.setup();
    await screen.findByText("ada");

    await user.click(screen.getByRole("button", { name: "New service account" }));
    const window = screen.getByRole("dialog", { name: "New service account" });
    await user.type(within(window).getByLabelText("Name"), "line-3");
    await user.click(within(window).getByRole("button", { name: "Create" }));
    await waitFor(() => expect(reads).toBe(2));
    await act(() => new Promise((settled) => setTimeout(settled, 0)));

    expect(screen.getByText("ada")).toBeTruthy();
  });

  // An account the person does not manage - their own, a peer's, a higher role's, as the
  // server says - is only read: its row shows its role and grants in words and opens no
  // window. Risk: a window offering changes the server refuses on every click.
  it("only reads an account the person does not manage", async () => {
    serve({
      "GET /api/users": () =>
        json([
          { ...ada, managed: false, roles: [], role: "Owner", grants: [] },
          { ...ada, name: "bob", role: "Operator", grants: ["TakeSnapshots"] },
        ]),
    });
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const bob = (await screen.findByRole("button", { name: "bob" })).closest("tr")!;

    expect(screen.queryByRole("button", { name: "ada" })).toBeNull();
    expect(within(screen.getByText("ada").closest("tr")!).getByText("Owner")).toBeTruthy();
    expect(within(bob).getByText("Operator")).toBeTruthy();
    expect(within(bob).getByText("Take snapshots")).toBeTruthy();
  });

  // An account's window offers exactly the roles the server offers, and for the role
  // chosen only the grants that add to it; choosing another role drops the grants that no
  // longer fit, so what is sent is what the server takes. Risk: a choice the server
  // refuses, or a grant kept out of sight that the change still sends.
  it("offers what the server offers and drops grants that no longer fit", async () => {
    const fetch = serve({ "GET /api/users": () => json([ada]), "PUT /api/users/ada/access": () => json(ada) });
    const sent = () => fetch.mock.calls.filter(([, init]) => init?.method === "PUT").map(([, init]) => JSON.parse(init?.body as string) as unknown);
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: "ada" }));
    const window = screen.getByRole("dialog", { name: "ada" });

    expect(
      within(window)
        .getAllByRole("radio")
        .map((radio) => radio.closest("label")!.textContent),
    ).toEqual([expect.stringMatching(/^Observer/), expect.stringMatching(/^Operator/)]);
    await user.click(within(window).getByLabelText(/^Operator/));
    await user.click(within(window).getByLabelText(/^Take snapshots/));
    await user.click(within(window).getByLabelText(/^Translate logs/));
    await user.click(within(window).getByLabelText(/^Observer/));
    expect(within(window).queryByLabelText(/^Take snapshots/)).toBeNull();
    await user.click(within(window).getByLabelText(/^Operator/));
    await user.click(within(window).getByRole("button", { name: "Save role and permissions" }));

    await waitFor(() => expect(sent()).toEqual([{ role: "Operator", grants: ["TranslateLogs"] }]));
  });

  // Of the roles the person may give, an account's window shows only those the server says
  // this account may take, and says how to get the others. Risk: a role chosen that the
  // server refuses, or a person left wondering where the administrator went.
  it("leaves out the roles an account cannot climb to, and says so", async () => {
    serve({ "GET /api/users": () => json([ada, { ...ada, name: "root2", role: "Auditor", roles: ["Observer", "Operator", "Auditor"] }]) });
    show(<UsersView me="root" offer={[...offer, { role: "Auditor", grants: [], service: true }]} switchesFourEyes={false} />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "ada" }));
    const below = screen.getByRole("dialog", { name: "ada" });
    expect(within(below).queryByLabelText(/^Auditor/)).toBeNull();
    expect(within(below).getByText(/go only to a new account/)).toBeTruthy();
    await user.click(within(below).getByRole("button", { name: "Close" }));

    await user.click(screen.getByRole("button", { name: "root2" }));
    const auditor = screen.getByRole("dialog", { name: "root2" });
    expect(within(auditor).getByLabelText(/^Auditor/)).toBeTruthy();
    expect(within(auditor).queryByText(/go only to a new account/)).toBeNull();
  });

  // A service account just made opens its own window, on the field of its
  // first key's purpose. Risk: a system account left without a key, which
  // can do nothing, because the next step was out of sight.
  it("opens a new service account's window on its keys", async () => {
    let reads = 0;
    serve({
      "GET /api/users": () => json(++reads === 1 ? [] : [line3]),
      "POST /api/users/services": () => new Response(""),
    });
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: "New service account" }));
    await user.type(within(screen.getByRole("dialog", { name: "New service account" })).getByLabelText("Name"), "line-3");
    await user.click(screen.getByRole("button", { name: "Create" }));

    const window = await screen.findByRole("dialog", { name: "line-3" });
    expect(document.activeElement).toBe(within(window).getByLabelText("Purpose"));
  });

  // What the server refuses on an account is said inside its window, where
  // the change was asked for, and the window stays open. Risk: a refusal shown
  // behind the window, or lost with it, read as a change made.
  it("says a refusal inside the account's window", async () => {
    serve({
      "GET /api/users": () => json([ada]),
      "PUT /api/users/ada/access": () => json({ code: "users.notManaged", message: "" }, 403),
    });
    show(<UsersView me="root" offer={offer} switchesFourEyes={false} />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "ada" }));
    const window = screen.getByRole("dialog", { name: "ada" });
    await user.click(within(window).getByLabelText(/^Operator/));
    await user.click(within(window).getByRole("button", { name: "Save role and permissions" }));

    expect((await within(window).findByRole("alert")).textContent).toContain("You manage only accounts");
    expect(screen.getByRole("dialog", { name: "ada" })).toBeTruthy();
  });
});
