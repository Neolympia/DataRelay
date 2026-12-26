import AxeBuilder from "@axe-core/playwright";
import type { JSHandle, Locator, Page } from "@playwright/test";
import type { Access } from "../src/access";
import { expect, firstPieces, founder, searchWith, serveSearch, signIn, studioHeaders, test, text, transactionRow, fromPersonMenu, eachPage } from "./studio";

// What axe finds against the rules of WCAG 2.2 at levels A and AA on the page
// as it stands, one line per element: the rule, then where.
async function findings(page: Page, where: string): Promise<string[]> {
  await page.evaluate(() => document.fonts.ready);
  const { violations } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22a", "wcag22aa"]).analyze();
  return violations.flatMap((violation) => violation.nodes.map((node) => `${where}: ${violation.id} at ${node.target.join(" ")}`));
}

// Rule: the pages a person signs in to, the founder's tabs, an opened station
// with its settings, its versions and one of its transactions with the PLC
// panel open, and the windows over them (adding a transaction, also with a
// problem shown; deleting one; comparing a version; adding a station, from a
// search and by hand; a new user and the window of an account the founder
// manages) meet WCAG 2.2 at levels A and AA as far as a machine can tell:
// names, roles, contrast, the language, landmarks. Checked on the real studio
// in a real browser, where contrast and what is hidden are known. Risk: a page
// that a screen reader, a keyboard or weaker eyes cannot use, unnoticed
// because nobody who needs it tried it.
test("the pages meet WCAG 2.2 AA as far as a machine can tell", async ({ page }) => {
  // About twenty looks of axe, nearly two minutes in Firefox beside the whole check.
  test.setTimeout(240_000);
  const problems: string[] = [];
  await page.goto("/");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
  problems.push(...(await findings(page, "sign in")));

  await signIn(page);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  problems.push(...(await findings(page, "stations")));

  await eachPage(page, async (name) => {
    await page.waitForLoadState("networkidle");
    problems.push(...(await findings(page, name)));
  });

  // An account the founder manages, since only those open a window; made once per browser.
  const managed = `Axe-${test.info().project.name}`;
  await page.request.post("/api/users", {
    headers: await studioHeaders(page),
    data: { name: managed, password: "an observer's password long enough", role: "Observer" },
  });
  await page.getByRole("button", { name: text("nav.users") }).click();
  await page.getByRole("button", { name: text("users.newPerson") }).click();
  const newPerson = page.getByRole("dialog", { name: text("users.newPerson") });
  await expect(newPerson).toBeVisible();
  problems.push(...(await findings(page, "new user")));
  await page.keyboard.press("Escape");
  await expect(newPerson).toHaveCount(0);
  await page.getByRole("main").getByRole("button", { name: managed, exact: true }).click();
  const account = page.getByRole("dialog", { name: managed });
  await expect(account).toBeVisible();
  problems.push(...(await findings(page, "account window")));
  await account.getByRole("button", { name: text("users.delete"), exact: true }).click();
  const deletingAccount = page.getByRole("dialog", { name: text("users.deleteTitle", { name: managed }) });
  await expect(deletingAccount).toBeVisible();
  problems.push(...(await findings(page, "account deletion question")));
  await deletingAccount.getByRole("button", { name: text("stations.cancel") }).click();
  await expect(deletingAccount).toHaveCount(0);
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: text("nav.stations") }).click();
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await expect(page.getByRole("button", { name: text("tx.add") })).toBeVisible();
  await page.waitForLoadState("networkidle");
  problems.push(...(await findings(page, "station")));

  await page.getByRole("button", { name: text("tx.add") }).click();
  const adding = page.getByRole("dialog", { name: text("tx.add") });
  await expect(adding).toBeVisible();
  problems.push(...(await findings(page, "dialog")));
  await adding.getByLabel(text("tx.name")).fill("Workability");
  await expect(adding.getByRole("alert")).toBeVisible();
  problems.push(...(await findings(page, "dialog with a problem")));
  await adding.getByRole("button", { name: text("stations.cancel") }).click();

  await page.getByRole("button", { name: text("settings.open") }).click();
  await expect(page.getByRole("heading", { name: text("settings.title") })).toBeVisible();
  await page.waitForLoadState("networkidle");
  problems.push(...(await findings(page, "settings")));
  await page.goBack();

  // Applied here, so there is a version whatever ran before.
  const applied = await page.request.post("/api/stations/linea1/apply", { headers: await studioHeaders(page), data: { reason: "A version to compare" } });
  expect(applied.ok()).toBe(true);
  await page.getByRole("button", { name: text("versions.title"), exact: true }).click();
  const version = page.getByRole("button", { name: new RegExp(`^${text("versions.name", { number: "\\d+" })}$`) }).first();
  await expect(version).toBeVisible();
  problems.push(...(await findings(page, "versions")));
  await version.click();
  await expect(page.getByRole("dialog").getByRole("radio", { name: text("compare.offline") })).toBeAttached();
  problems.push(...(await findings(page, "version compared")));
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.goBack();

  await transactionRow(page, "Workability").click();
  await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toBeVisible();
  await page.waitForLoadState("networkidle");
  problems.push(...(await findings(page, "transaction")));

  const panel = page.getByRole("button", { name: text("plc.panel"), exact: true });
  if ((await panel.getAttribute("aria-expanded")) !== "true") {
    await panel.click();
  }
  await expect(page.getByRole("complementary", { name: text("plc.panel") }).getByRole("list")).toBeVisible();
  problems.push(...(await findings(page, "PLC panel")));

  await page.getByRole("button", { name: text("prog.delete") }).click();
  const deleting = page.getByRole("dialog", { name: text("prog.deleteTitle", { name: "Workability" }) });
  await expect(deleting).toBeVisible();
  problems.push(...(await findings(page, "delete dialog")));
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: text("nav.stations") }).click();
  await page.getByRole("button", { name: text("databases.add") }).click();
  const addingDatabase = page.getByRole("dialog", { name: text("databases.add") });
  await expect(addingDatabase).toBeVisible();
  problems.push(...(await findings(page, "new database")));
  await page.keyboard.press("Escape");
  await expect(addingDatabase).toHaveCount(0);
  await page.getByRole("button", { name: /^demodb$/i }).click();
  const database = page.getByRole("dialog", { name: /^demodb$/i });
  await expect(database.getByText(text("databases.standing.Unreachable"), { exact: true })).toBeVisible();
  problems.push(...(await findings(page, "database window")));
  await page.keyboard.press("Escape");
  await expect(database).toHaveCount(0);

  const { controller } = await firstPieces(page);
  await serveSearch(page, searchWith(controller.name));
  await page.getByRole("button", { name: text("stations.add") }).click();
  const creating = page.getByRole("dialog", { name: text("stations.new") });
  await expect(creating.getByRole("button", { name: "CPU 1516F-3 PN/DP" })).toBeVisible();
  problems.push(...(await findings(page, "new station, search")));
  await creating.getByRole("button", { name: text("search.manual") }).click();
  await expect(creating.getByRole("button", { name: text("stations.create") })).toBeVisible();
  problems.push(...(await findings(page, "new station, by hand")));

  expect(problems).toEqual([]);
});

// Rule: a station that needs somebody, lit pink on its tile in the stations'
// grid and on its opened page's head, meets WCAG 2.2 at levels A and AA as far
// as a machine can tell, its dark text, buttons and focus on the pink
// included; tile and head at rest are a plain colour, not the flood's
// gradient, so axe can measure the text over them. So does a window opened
// from that head, which lies on the ground and takes none of the head's
// colours. The engine's state is stood in for, and the live channel brings
// none of its own, since the studio under test has no PLC to fail against; the
// page is the real one. Risk: the head shown at the worst moment, when a line
// has stopped, being the one a screen reader or weaker eyes cannot read, or a
// window over it with a Cancel nobody can see.
test("a station that needs somebody meets WCAG 2.2 AA as far as a machine can tell", async ({ page }) => {
  const waiting = {
    name: "Linea1",
    address: "localhost:4840",
    status: "Waiting",
    since: new Date().toISOString(),
    lastConnectionError: "Connection refused",
    warnings: [],
    transactions: [],
  };
  await page.route("/api/state", (route) => route.fulfill({ json: { version: 1, stations: [waiting] } }));
  // The file as the list tells it, said to run, so the page joins it to the state above.
  await page.route("/api/stations", async (route) => {
    const list = (await (await route.fetch()).json()) as { stations: { name: string | null; online: string | null }[] };
    await route.fulfill({ json: { stations: list.stations.map((each) => (each.name === "Linea1" ? { ...each, online: "Linea1" } : each)) } });
  });
  // The channel stays up, as the list of files is read only while it is, but the server's
  // state never reaches the page through it. A frame may hold several messages, each
  // ended by the record separator, and the handshake's answer can share one with the
  // first state: only the state's messages are dropped, so the channel still opens.
  await page.routeWebSocket(/\/hub\/live/, (socket) => {
    const server = socket.connectToServer();
    server.onMessage((frame) => {
      if (typeof frame !== "string") {
        socket.send(frame);
        return;
      }
      const kept = frame
        .split("\x1e")
        .filter((message) => message !== "")
        .filter((message) => {
          const parsed = JSON.parse(message) as { type?: number; target?: string };
          return !(parsed.type === 1 && parsed.target === "state");
        });
      if (kept.length > 0) {
        socket.send(kept.map((message) => message + "\x1e").join(""));
      }
    });
  });
  await signIn(page);
  const tile = page.getByRole("link", { name: "Linea1", exact: true });
  await expect(tile).toHaveAccessibleDescription(/Connection refused/);
  const problems = await findings(page, "lit tile");
  await tile.click();
  await expect(page.getByText("Connection refused")).toBeVisible();
  problems.push(...(await findings(page, "lit station")));
  await page.getByRole("button", { name: text("offline.takeOffline") }).click();
  await expect(page.getByRole("dialog")).toBeVisible();
  problems.push(...(await findings(page, "window over a lit station")));
  expect(problems).toEqual([]);
});

// The screens shown before anybody signs in, each as the studio's answer
// about who is there would open it.
const standalone: { name: string; access: Access }[] = [
  { name: "first start", access: { setupRequired: true, keyPasswordsOffered: true, user: null } },
  {
    name: "locked key",
    access: { setupRequired: false, user: null, locked: { shutForSeconds: null, codeLocation: "C:\\ProgramData\\DataRelay\\unlock-code.txt" } },
  },
  {
    name: "lost key",
    access: {
      setupRequired: false,
      user: null,
      lostKey: {
        lost: true,
        outOfReach: false,
        keeperUnreachable: null,
        keyFile: "C:\\ProgramData\\DataRelay\\data.key",
        account: "NT SERVICE\\DataRelay",
        codeFile: "C:\\ProgramData\\DataRelay\\start-over-code.txt",
        setAsideIn: "C:\\ProgramData\\DataRelay\\set-aside",
        keptForDays: 30,
      },
    },
  },
];

// Rule: the screens before signing in (the first start, the key locked
// under the administrators' passwords, the key that will not open), what the
// sign-in says of a forgotten password and a refused sign-in meet WCAG 2.2
// at levels A and AA as far as a machine can tell. The studio's answer about
// who is there is stood in for, since one installation cannot be in all these
// states at once; the page is the real one. Risk: the screens met at the
// worst moment, when DataRelay cannot start, being the ones a screen reader
// cannot read.
test("the screens before signing in meet WCAG 2.2 AA as far as a machine can tell", async ({ page }) => {
  const problems: string[] = [];
  for (const { name, access } of standalone) {
    await page.route("/api/access", (route) => route.fulfill({ json: access }));
    await page.goto("/");
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    await expect(page.locator("[data-boot-mark]")).toHaveCount(0);
    problems.push(...(await findings(page, name)));
    await page.unroute("/api/access");
  }

  await page.goto("/");
  await page.getByRole("button", { name: text("access.forgot") }).click();
  await expect(page.getByText(text("access.forgotOwner"))).toBeVisible();
  problems.push(...(await findings(page, "forgotten password")));
  await page.getByLabel(text("access.name")).fill("Nobody");
  await page.getByLabel(text("access.password")).fill("not the password of anybody");
  await page.getByRole("button", { name: text("access.signIn") }).click();
  await expect(page.getByRole("alert")).toBeVisible();
  problems.push(...(await findings(page, "sign in refused")));

  expect(problems).toEqual([]);
});

// Rule: the browser's window is named after what is shown, most particular
// first, then the studio: the sign-in is the studio alone, a tab adds its
// name, an opened station its name, and its settings or a transaction the
// page's, whether reached from the studio or opened at its address. Risk:
// several tabs of the studio that nobody, and no screen reader, can tell
// apart.
test("the window is named after the page shown", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
  await expect(page).toHaveTitle(text("app.title"));

  await signIn(page);
  await expect(page).toHaveTitle(`${text("nav.stations")} · ${text("app.title")}`);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await expect(page).toHaveTitle(`Linea1 · ${text("app.title")}`);
  await page.getByRole("button", { name: text("settings.open") }).click();
  await expect(page).toHaveTitle(`${text("settings.title")} · Linea1 · ${text("app.title")}`);
  await page.goBack();
  await transactionRow(page, "Workability").click();
  await expect(page).toHaveTitle(`Workability · Linea1 · ${text("app.title")}`);
  await page.reload();
  await expect(page).toHaveTitle(`Workability · Linea1 · ${text("app.title")}`);
  await page.getByRole("button", { name: text("nav.users") }).click();
  await expect(page).toHaveTitle(`${text("nav.users")} · ${text("app.title")}`);

  await fromPersonMenu(page, "access.signOut");
  await expect(page).toHaveTitle(text("app.title"));
});

// Rule: the first Tab on a page of the studio reaches a control, shown only
// then, that takes the focus past the header to the page's content. Risk: a
// keyboard user going through every tab of the header on each page.
test("the first Tab offers to skip to the content", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  const skip = page.getByRole("button", { name: text("nav.skip") });
  await expect(skip).not.toBeInViewport();

  await page.keyboard.press("Tab");
  await expect(skip).toBeFocused();
  await expect(skip).toBeInViewport();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("main")).toBeFocused();
  await page.keyboard.press("Tab");
  expect(await page.evaluate(() => document.activeElement?.closest("main") !== null)).toBe(true);
});

// The look of an element and of the box around it, in all a focus ring can
// change: outline, shadow, border, fill, text, and the element's own
// pseudo-elements, which draw the station tile's corners.
function look(element: Element): string {
  const parts = (style: CSSStyleDeclaration) =>
    [
      style.outlineStyle,
      style.outlineWidth,
      style.outlineColor,
      style.boxShadow,
      style.borderColor,
      style.backgroundColor,
      style.color,
      style.textDecorationLine,
    ].join(" ");
  const around = element.parentElement;
  return [
    getComputedStyle(element),
    getComputedStyle(element, "::before"),
    getComputedStyle(element, "::after"),
    ...(around === null ? [] : [getComputedStyle(around)]),
  ]
    .map(parts)
    .join(" | ");
}

// Puts the start of Tab's path at the top of the page, or of the window open
// over it: a mark that takes the focus without being a stop, and goes once
// the focus leaves it. Past the last stop a browser may lend the focus to its
// own bar, and Firefox's does not give it back.
async function fromTheTop(page: Page) {
  await page.evaluate(() => {
    const mark = document.createElement("span");
    mark.tabIndex = -1;
    (document.querySelector("dialog[open]") ?? document.body).prepend(mark);
    mark.focus();
    mark.addEventListener("blur", () => mark.remove(), { once: true });
  });
}

// What has the focus: a control met for the first time, one met already, or
// nothing on the page.
async function nextStop(page: Page) {
  await page.keyboard.press("Tab");
  const focused = await page.evaluateHandle(() => document.activeElement);
  const met = await focused.evaluate((element) => {
    const stops = (window as unknown as { stops: WeakSet<Element> }).stops;
    if (element === null || element === document.body) {
      return "outside";
    }
    if (stops.has(element)) {
      return "again";
    }
    stops.add(element);
    return "new";
  });
  return { focused, met };
}

// Goes once through every stop of Tab on the page as it stands, or in the
// window open over it, and says each stop that is not on screen or that
// looks the same with the focus as without it, seen once Tab has moved on:
// the browser decides what shows the focus as it would for a person.
async function walk(page: Page, where: string, most = 250): Promise<string[]> {
  const problems: string[] = [];
  await page.evaluate(() => Object.assign(window, { stops: new WeakSet<Element>() }));
  await fromTheTop(page);
  let left: { name: string; shown: string; focused: JSHandle<Element | null> } | null = null;
  for (let pressed = 0; pressed < most; pressed++) {
    const { focused, met } = await nextStop(page);
    // Past the last stop Firefox keeps the focus where it was while lending
    // it to its bar: that stop is seen without the focus in Chromium alone.
    const moved = left !== null && !(await focused.evaluate((element, before) => element === before, left.focused));
    if (left !== null && moved && (await left.focused.evaluate(look)) === left.shown) {
      problems.push(`${where}: ${left.name} looks the same with the focus`);
    }
    if (met !== "new") {
      return problems;
    }
    const name = await focused.evaluate(
      (element) => `${element!.tagName.toLowerCase()} "${(element!.getAttribute("aria-label") ?? element!.textContent ?? "").trim().slice(0, 40)}"`,
    );
    if (await focused.evaluate((element) => element!.getClientRects().length === 0)) {
      problems.push(`${where}: ${name} has the focus and is not shown`);
    }
    left = { name, shown: await focused.evaluate(look), focused };
  }
  problems.push(`${where}: still going after ${most} stops`);
  return problems;
}

// Presses Tab from the top until the control has the focus, as a person
// without a mouse.
async function tabTo(target: Locator) {
  const page = target.page();
  await page.evaluate(() => Object.assign(window, { stops: new WeakSet<Element>() }));
  await fromTheTop(page);
  for (;;) {
    const { met } = await nextStop(page);
    if (await target.evaluate((element) => element === document.activeElement)) {
      return;
    }
    if (met !== "new") {
      throw new Error("Tab never reached the control.");
    }
  }
}

// Rule: the studio is used from the keyboard alone, from signing in to a
// transaction and a window over it: every control is reached by Tab, every
// stop is on screen and looks different while it has the focus, and Enter
// opens what a click opens. Tried in the real browsers, which decide
// what shows the focus. Risk: a person without a mouse who cannot reach a
// control, or cannot tell which one Enter would press.
test("the studio is used from the keyboard alone, the focus always shown", async ({ page }) => {
  test.setTimeout(240_000);
  // A change of look that eases in would be measured halfway.
  await page.addInitScript(() => {
    document.addEventListener("DOMContentLoaded", () => {
      const still = document.createElement("style");
      still.textContent = "*, *::before, *::after { transition: none !important; animation: none !important; }";
      document.head.append(still);
    });
  });
  const problems: string[] = [];
  await page.goto("/");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
  problems.push(...(await walk(page, "sign in")));

  await tabTo(page.getByLabel(text("access.name")));
  await page.keyboard.type(founder.name);
  await tabTo(page.getByLabel(text("access.password")));
  await page.keyboard.type(founder.password);
  await page.keyboard.press("Enter");
  const station = page.getByRole("link", { name: "Linea1", exact: true });
  await expect(station).toBeVisible();
  problems.push(...(await walk(page, "stations")));

  await tabTo(station);
  await page.keyboard.press("Enter");
  const add = page.getByRole("button", { name: text("tx.add") });
  await expect(add).toBeVisible();
  problems.push(...(await walk(page, "station")));

  await tabTo(add);
  await page.keyboard.press("Enter");
  const adding = page.getByRole("dialog", { name: text("tx.add") });
  await expect(adding).toBeVisible();
  problems.push(...(await walk(page, "dialog")));
  await page.keyboard.press("Escape");
  await expect(adding).toHaveCount(0);

  await tabTo(transactionRow(page, "Workability"));
  await page.keyboard.press("Enter");
  await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toBeVisible();
  problems.push(...(await walk(page, "transaction")));

  expect(problems).toEqual([]);
});
