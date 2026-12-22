import { act, screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { json, serve, show } from "../testing";
import type { DatabaseList, Standing } from "./databases";
import { DatabasesPanel } from "./DatabasesPanel";

const kept: DatabaseList = {
  keyState: "Usable",
  providers: [{ name: "SqlServer", label: "piece.sqlServer" }],
  credentials: [
    {
      name: "DemoDb",
      state: "Sealed",
      provider: "SqlServer",
      connection: { parts: { server: "sql01", database: "Plant", login: "writer", trustCertificate: true }, holdsMore: false },
      stations: ["line1"],
    },
    { name: "Spare", state: "Absent", provider: null, connection: null, stations: ["line2"] },
    { name: "Moved", state: "Unreadable", provider: null, connection: null, stations: [] },
  ],
};

const refused: Standing = { name: "DEMODB", standing: "LoginRefused", detail: "Login failed for user 'writer'.", checkedAt: "2026-12-20T08:00:00Z" };
const online: Standing = { ...refused, standing: "Online", detail: null };

const studio = (list: DatabaseList = kept) => ({
  "GET /api/credentials": () => json(list),
  "GET /api/credentials/standings": () => json([refused]),
});

const rowOf = async (name: string) => within((await screen.findByRole("button", { name })).closest("li")!);

describe("DatabasesPanel", () => {
  // Each database says in a word whether it answers, where it is and who uses
  // it, its answer matched whatever the case of its name; one with no
  // connection, or one that will not read, says that instead. Risk: a database
  // that stops its stations shown as one that works.
  it("says how each database stands", async () => {
    serve(studio());
    show(<DatabasesPanel />);

    const demo = await rowOf("DemoDb");
    expect(await demo.findByText("Login refused")).toBeTruthy();
    expect(demo.getByText("sql01 / Plant")).toBeTruthy();
    expect(demo.getByText("line1")).toBeTruthy();
    expect((await rowOf("Spare")).getByText("Not set")).toBeTruthy();
    expect((await rowOf("Moved")).getByText("Unreadable")).toBeTruthy();
  });

  // A database opened shows its connection as kept but for the password, whose
  // field is empty and holds Save until it is typed; the reason it does not
  // answer stands with the driver's message, and a check asked for replaces
  // it. Risk: a window that seems to hold a password the page never has, or a
  // fault mended that still reads as one.
  it("opens on the connection kept, and checks it when asked", async () => {
    serve({ ...studio(), "POST /api/credentials/DemoDb/check": () => json(online) });
    show(<DatabasesPanel />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "DemoDb" }));
    const window = within(screen.getByRole("dialog", { name: "DemoDb" }));
    expect(window.getByLabelText("Server")).toHaveProperty("value", "sql01");
    expect(window.getByLabelText("User")).toHaveProperty("value", "writer");
    expect(window.getByLabelText("Password")).toHaveProperty("value", "");
    expect(window.getByRole("button", { name: "Save" })).toHaveProperty("disabled", true);
    expect(await window.findByText("Login failed for user 'writer'.")).toBeTruthy();

    await user.click(window.getByRole("button", { name: "Check now" }));
    expect(await window.findByText("Online")).toBeTruthy();
    expect(window.queryByText("Login failed for user 'writer'.")).toBeNull();
  });

  // A new database is sent by its parts, tried as it is typed without being
  // saved, and what a trial answered goes as soon as a field changes. Risk: a
  // connection saved other than the one typed, or an "Online" beside a server
  // that was never asked.
  it("tries a new connection before saving it", async () => {
    const fetch = serve({ ...studio(), "POST /api/credentials/check": () => json({ standing: "Online", detail: null }) });
    show(<DatabasesPanel />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Add database" }));
    const window = within(screen.getByRole("dialog", { name: "Add database" }));
    await user.type(window.getByLabelText("Name"), "PlantDb");
    await user.type(window.getByLabelText("Server"), "sql02");
    await user.type(window.getByLabelText("Database"), "Plant");
    expect(window.getByRole("button", { name: "Test connection" })).toHaveProperty("disabled", true);
    await user.click(window.getByLabelText("DataRelay's account"));
    await user.click(window.getByRole("button", { name: "Test connection" }));

    expect(await window.findByText("Online")).toBeTruthy();
    const sent = fetch.mock.calls.find(([path]) => path === "/api/credentials/check")?.[1]?.body;
    expect(JSON.parse(sent as string)).toEqual({
      provider: "SqlServer",
      server: "sql02",
      database: "Plant",
      login: null,
      password: null,
      trustCertificate: false,
    });

    await user.type(window.getByLabelText("Server"), "x");
    expect(window.queryByText("Online")).toBeNull();
  });

  // An answer asked for before a person's check, and come back after it, does
  // not replace the check's. Risk: a database just mended shown as still out
  // of reach, by the late answer of the server it no longer uses.
  it("keeps a check's answer over an older reading that comes back later", async () => {
    let release = () => {};
    const late = new Promise<void>((resolve) => (release = resolve));
    serve({
      ...studio(),
      "GET /api/credentials/standings": async () => {
        await late;
        return json([refused]);
      },
      "POST /api/credentials/DemoDb/check": () => json(online),
    });
    show(<DatabasesPanel />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "DemoDb" }));
    const window = within(screen.getByRole("dialog", { name: "DemoDb" }));
    await user.click(window.getByRole("button", { name: "Check now" }));
    expect(await window.findByText("Online")).toBeTruthy();
    release();
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(window.getByText("Online")).toBeTruthy();
  });

  // While the data key is locked nothing can be saved: the head says so, and
  // no database can be added or changed. Risk: a form filled in full only to
  // be refused, with a password typed for nothing.
  it("offers no change while the data key is locked", async () => {
    serve(studio({ ...kept, keyState: "Locked" }));
    show(<DatabasesPanel />);
    const user = userEvent.setup();

    expect(await screen.findByText("Key locked")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Add database" })).toHaveProperty("disabled", true);
    await user.click(screen.getByRole("button", { name: "DemoDb" }));
    const window = within(screen.getByRole("dialog", { name: "DemoDb" }));
    await user.type(window.getByLabelText("Password"), "secret");
    expect(window.getByRole("button", { name: "Save" })).toHaveProperty("disabled", true);
  });
});
