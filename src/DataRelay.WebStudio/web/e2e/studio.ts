import { test as base, expect, type Page } from "@playwright/test";
import type { Catalog } from "../src/catalog";
import type { Search } from "../src/search/search";
import en from "../src/i18n/en";
import { pieceText } from "../src/pieceLabel";

// The founder is created once, by first-account.spec.ts, on the fresh
// installation e2e/start-studio.mjs starts; every other test signs in with it.
export const founder = { name: "Founder", password: "a sentence long enough to be a password" };

// The page's own English texts, so a change of wording moves the tests with it.
export function text(key: keyof typeof en, values: Record<string, string | number> = {}): string {
  const message = en[key];
  const template = typeof message === "string" ? message : message.other;
  return template.replace(/\{(\w+)\}/g, (_, name: string) => String(values[name]));
}

// An exception nobody caught leaves the page half drawn while the part a test
// looks at may still pass; any such exception fails the test it happens in.
export const test = base.extend<{ uncaught: void }>({
  uncaught: [
    async ({ page }, use) => {
      const errors: string[] = [];
      page.on("pageerror", (error) => errors.push(error.message));
      await use();
      expect(errors).toEqual([]);
    },
    { auto: true },
  ],
});

export async function signIn(page: Page, password = founder.password, name = founder.name) {
  await page.goto("/");
  await page.getByLabel(text("access.name")).fill(name);
  await page.getByLabel(text("access.password")).fill(password);
  await page.getByRole("button", { name: text("access.signIn") }).click();
}

// What the page adds to every call to the API: the studio's own header, and
// the session's proof, which it keeps in its storage.
export async function studioHeaders(page: Page) {
  return { "X-DataRelay": "1", "X-DataRelay-Session": await page.evaluate(() => localStorage.getItem("datarelay.session") ?? "") };
}

// Puts a station's saved file online as the page does, naming the one a
// comparison has just shown.
export async function applyStation(page: Page, id: string, reason: string) {
  const headers = await studioHeaders(page);
  const { stamp } = (await (await page.request.get(`/api/stations/${id}/compare`, { headers })).json()) as { stamp: string };
  return page.request.post(`/api/stations/${id}/apply`, { headers, data: { reason, stamp } });
}

// The server's catalog, so a test offers and expects the pieces the studio
// has instead of naming them.
export async function readCatalog(page: Page): Promise<Catalog> {
  const read = await page.request.get("/api/catalog", { headers: await studioHeaders(page) });
  expect(read.ok()).toBe(true);
  return (await read.json()) as Catalog;
}

// A piece, or a field of its section, as the page shows it.
export const pieceShown = (label: string) => pieceText(text, label);

// The first controller of the server's catalog, as a new station starts on
// it, the protocol that reaches it, the label of that protocol's address,
// and the first field of its section that offers a choice, if any.
export async function firstPieces(page: Page) {
  const known = await readCatalog(page);
  const controller = known.controllers.at(0);
  const protocol = controller && known.protocols.find((each) => each.controllers.includes(controller.name));
  if (!controller || !protocol) {
    throw new Error("The catalog offers no controller with a protocol that reaches it.");
  }
  const address = pieceShown(protocol.address.label);
  const choice = protocol.fields.find((each) => each.choices.length > 1);
  return { known, controller, address, choice };
}

// Each browser adds a station of its own beside the demo one, through the
// API, and deletes it at the end, so the stations the other tests count
// stay as they are. Its controller is the one named, or else the first of
// the catalog, since only a known controller lets its transactions be
// checked; its address is taken as the caller writes it, and the protocol
// completes it as it would a person's.
export async function withStation(page: Page, name: string, endpoint: string, body: () => Promise<void>, controller?: string) {
  await signIn(page);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  const chosen = controller ?? (await firstPieces(page)).controller.name;
  const created = await page.request.post("/api/stations", { headers: await studioHeaders(page), data: { name, endpoint, controller: chosen } });
  expect(created.ok()).toBe(true);
  const { id } = (await created.json()) as { id: string };
  try {
    await body();
  } finally {
    await page.request.post(`/api/stations/${encodeURIComponent(id)}/delete`, { headers: await studioHeaders(page), data: { reason: "Browser test" } });
  }
}

// Opens the window of a new station at its second step, as whoever enters it
// by hand. The search of devices it opens with is answered here with one
// already over: a test about something else sends nothing to the network of
// the computer it runs on.
export async function newStation(page: Page) {
  await page.route("/api/search", (route) =>
    route.fulfill({
      json: { search: { state: "Finished", started: "2026-01-01T00:00:00Z", ended: "2026-01-01T00:00:01Z", sources: [], trying: null, devices: [] } },
    }),
  );
  await page.getByRole("button", { name: text("stations.add") }).click();
  const adding = page.getByRole("dialog", { name: text("stations.new") });
  await adding.getByRole("button", { name: text("search.manual") }).click();
  return adding;
}

// A transaction's row in its station's ledger, by the button named after it,
// which lies over the whole row: one click anywhere on the row opens it.
export function transactionRow(page: Page, name: string) {
  return page.locator(`#transaction-${name}`).getByRole("button", { name, exact: true });
}

// Opens the station from the grid and adds a transaction to its file.
export async function addTransaction(page: Page, stationName: string, name: string) {
  await page.getByRole("link", { name: stationName, exact: true }).click();
  await page.getByRole("button", { name: text("tx.add") }).click();
  const adding = page.getByRole("dialog", { name: text("tx.add") });
  await adding.getByLabel(text("tx.name")).fill(name);
  await adding.getByRole("button", { name: text("stations.create") }).click();
}

// The menu under the signed-in person's name, which shows once somebody is in.
export function personMenu(page: Page) {
  return page.getByRole("banner").getByRole("button", { name: text("nav.signedInAs", { name: "" }).trim() });
}

// The person menu's items: My account and Sign out.
export async function fromPersonMenu(page: Page, key: "nav.account" | "access.signOut") {
  await personMenu(page).click();
  await page
    .getByRole("banner")
    .getByRole("button", { name: text(key), exact: true })
    .click();
}

// The menu of pages that takes the top bar's tabs' place on a phone, named after the page shown.
function pagesMenu(page: Page) {
  return page.getByRole("banner").getByRole("button", { name: `${text("nav.pages")}:` });
}

const auditPages = { "nav.auditLogTab": "nav.audit", "nav.auditCopyTab": "nav.auditCopy", "nav.logAliasesTab": "nav.logAliases" } as const;

// One of the audit's pages: on a phone from the menu of pages, elsewhere through the
// Audit tab and, when the person has more than one of them, the row under it.
export async function openAudit(page: Page, key: keyof typeof auditPages) {
  const banner = page.getByRole("banner");
  // Signed in for good, so the menu of pages shows if this is a phone.
  await expect(personMenu(page)).toBeVisible();
  if (await pagesMenu(page).isVisible()) {
    await pagesMenu(page).click();
    await banner.getByRole("button", { name: text(auditPages[key]), exact: true }).click();
    return;
  }
  const tab = banner.getByRole("button", { name: text("nav.auditGroup"), exact: true });
  await tab.click();
  await expect(tab).toHaveAttribute("aria-current", "page");
  const row = banner.getByRole("navigation", { name: text("nav.auditGroup") });
  if ((await row.count()) > 0) {
    await row.getByRole("button", { name: text(key), exact: true }).click();
  }
}

// Every page the header offers, opened in turn and handed to visit by the name it was
// reached by: the top bar's tabs and the audit's row, or on a phone the menu of pages;
// then My account, from the person menu.
export async function eachPage(page: Page, visit: (name: string) => Promise<void>) {
  const banner = page.getByRole("banner");
  const menu = pagesMenu(page);
  if (await menu.isVisible()) {
    await menu.click();
    const names = await banner.getByRole("listitem").getByRole("button").allTextContents();
    await menu.click();
    for (const name of names) {
      await menu.click();
      await banner.getByRole("button", { name, exact: true }).click();
      await expect(menu).toHaveAccessibleName(`${text("nav.pages")}: ${name}`);
      await visit(name);
    }
  } else {
    const tabs = banner.getByRole("navigation", { name: text("nav.pages") }).getByRole("button");
    const row = banner.getByRole("navigation", { name: text("nav.auditGroup") }).getByRole("button");
    for (const name of await tabs.allTextContents()) {
      const tab = tabs.getByText(name, { exact: true });
      await tab.click();
      await expect(tab).toHaveAttribute("aria-current", "page");
      const within = await row.allTextContents();
      for (const each of within) {
        await row.getByText(each, { exact: true }).click();
        await expect(row.getByText(each, { exact: true })).toHaveAttribute("aria-current", "page");
        await visit(each);
      }
      if (within.length === 0) {
        await visit(name);
      }
    }
  }
  await fromPersonMenu(page, "nav.account");
  await expect(personMenu(page)).toBeVisible();
  await visit(text("nav.account"));
}

// The founder creates an account of the given role, then hands the page over
// to it. Both browsers share one installation and an account name is taken
// once, so the name is the browser's own, and creating it again does nothing
// when another test of the same browser ran first.
export async function signInAsNew(page: Page, name: string, password: string, role: string) {
  await signIn(page);
  await expect(personMenu(page)).toBeVisible();
  await page.request.post("/api/users", { headers: await studioHeaders(page), data: { name, password, role } });
  await fromPersonMenu(page, "access.signOut");
  await page.getByLabel(text("access.name")).fill(name);
  await page.getByLabel(text("access.password")).fill(password);
  await page.getByRole("button", { name: text("access.signIn") }).click();
}

// A search over, with one device found of the controller named, its name
// long enough to test how the page fits it.
export function searchWith(controller: string): Search {
  return {
    state: "Finished",
    started: "2026-01-01T00:00:00Z",
    sources: [{ kind: "Network", name: "Ethernet 2 - 192.168.100.0/24", interface: "Ethernet 2", done: 254, total: 254, found: 1, obstacle: null }],
    trying: null,
    leftOut: false,
    devices: [
      {
        controller,
        model: "CPU 1516F-3 PN/DP",
        orderNumber: "6ES7 516-3FP03-0AB0",
        firmware: "V3.1.2",
        name: "plc-assembly-line-north-cell-04",
        address: "192.168.100.240",
        otherAddresses: [],
        mac: "28:63:36:AA:BB:CC",
        neighbourOf: null,
        neighbourPort: null,
        station: null,
        probes: [],
        answers: [],
        state: "Ready",
      },
    ],
  };
}

// The studio's search answered with the one given, and a new one refused as
// already under way: a test sends nothing to the network it runs on.
export async function serveSearch(page: Page, search: Search) {
  await page.route("/api/search", (route) => route.fulfill({ json: route.request().method() === "GET" ? { search } : { began: false } }));
}

export { expect };
