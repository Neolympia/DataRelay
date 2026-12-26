import { command, fileOf, incoming, stationFiles } from "./installation.mjs";
import { expect, founder, studioHeaders, test, text, personMenu } from "./studio";

// Rule: a fresh installation, opened from the machine it runs on, offers a new
// installation or a restore from a snapshot and no sign-in; the restore takes a
// snapshot and a key copy, each chosen or dropped in a place of its own, and a
// pair that will not open is refused with its own message, leaving the first
// start as it was. Risk: a restore that half happens on files of the wrong
// kind, or a first start that no longer leads to an account.
test("a fresh installation offers a restore, which refuses files that are not a snapshot and a key copy", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toHaveCount(0);
  await page.getByRole("button", { name: text("firstStart.restoreTitle") }).click();

  const restore = page.getByRole("button", { name: text("firstStart.restore"), exact: true });
  await expect(restore).toBeDisabled();
  await page.getByLabel(text("firstStart.snapshot"), { exact: true }).setInputFiles(fileOf("line.drsnapshot", "not a snapshot"));
  await page.getByLabel(text("firstStart.keyCopy"), { exact: true }).setInputFiles(fileOf("line.drkey", "not a key copy"));
  await expect(page.getByText("line.drsnapshot")).toBeVisible();
  await expect(page.getByText("line.drkey")).toBeVisible();
  await page.getByLabel(text("keyCopy.filePassword")).fill("Forno linea 3: pressa ferma!");
  await restore.click();

  await expect(page.getByText(text("keyCopy.damaged"))).toBeVisible();
  await page.getByRole("button", { name: text("firstStart.back") }).click();
  await expect(page.getByRole("button", { name: text("firstStart.new") })).toBeVisible();
});

// Rule: the first account's form asks for the one-time code only when the
// server answers that the code is what is missing; any other refusal, a 403
// included, is shown as it is and no code field appears. Risk: a person sent
// looking for a code that would not help, while the real cause goes unread.
test("the first account's form asks for the one-time code only when the server does", async ({ page }) => {
  const codes = ["access.setupAlreadyDone", "access.setupNeedsCode"] as const;
  let answered = 0;
  await page.route("/api/access/setup", (route) => route.fulfill({ status: 403, json: { code: codes[answered++], message: "", values: {} } }));
  await page.goto("/");
  await page.getByRole("button", { name: text("firstStart.new") }).click();
  await page.getByLabel(text("access.name")).fill(founder.name);
  await page.getByLabel(text("access.password"), { exact: true }).fill(founder.password);
  await page.getByLabel(text("access.repeatPassword")).fill(founder.password);
  const create = page.getByRole("button", { name: text("access.createAccount") });

  await create.click();
  await expect(page.getByText(text("access.setupAlreadyDone"))).toBeVisible();
  await expect(page.getByLabel(text("access.code"))).toHaveCount(0);

  await create.click();
  await expect(page.getByText(text("access.setupNeedsCode"))).toBeVisible();
  await expect(page.getByLabel(text("access.code"))).toBeVisible();
});

// Rule: a new installation goes on to the form for the first account;
// creating the account signs its founder in and opens the stations. Risk: an
// installation nobody can enter, or one whose first page asks for a password
// that does not exist yet.
test("a fresh installation creates its first account and signs the founder in", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: text("firstStart.new") }).click();
  await expect(page.getByText(text("access.setupIntro"))).toBeVisible();

  await page.getByLabel(text("access.name")).fill(founder.name);
  await page.getByLabel(text("access.password"), { exact: true }).fill(founder.password);
  await page.getByLabel(text("access.repeatPassword")).fill(founder.password);
  await page.getByRole("button", { name: text("access.createAccount") }).click();

  await expect(personMenu(page)).toBeVisible();
  await expect(page.getByRole("banner").getByText(founder.name)).toBeVisible();
});

// Rule: the terminal's commands reach the running studio over its local
// channel and sign in with an account: the demo stations' files come in as the
// page saves a station and are then deleted, and their credential is kept
// from a line piped in. Risk: an installation whose stations and credentials
// can be set only from the page, or a station left in clear beside its sealed
// copy.
test("the terminal imports the demo stations and sets their credential", () => {
  const imported = command(founder, [], "stations", "import", incoming);
  expect(imported.status, imported.output).toBe(0);
  expect(stationFiles()).toEqual([]);

  // It points at a port nobody listens on, so asking for a signature finds no
  // database on every machine, whether or not it runs that database.
  const connection = "Server=127.0.0.1,1;Database=DemoDb;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=2;Pooling=false";
  const kept = command(founder, [connection], "credentials", "set", "DemoDb");
  expect(kept.status, kept.output).toBe(0);
});

// Rule: any path the studio does not serve opens the page, which routes it in
// the browser, except one under the API, the live channel or MCP, which
// answers 404. Risk: an address typed by hand that shows nothing, or a command
// or script that calls a route that does not exist and reads the page's HTML,
// with 200, as if the call had worked.
test("an unknown path opens the page, an unknown route answers 404", async ({ page }) => {
  await page.goto("/stations/line-3");
  await expect(page.getByRole("banner").getByText(text("app.title"))).toBeVisible();

  for (const route of ["/api/no-such-route", "/hub/no-such-channel", "/mcp/no-such-route"]) {
    expect((await page.request.get(route, { headers: await studioHeaders(page) })).status(), route).toBe(404);
  }
});
