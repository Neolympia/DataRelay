import { expect, pieceShown, readCatalog, signIn, test, text } from "./studio";

const malformed = "not a connection string";
// A port nobody listens on, so every machine finds no server there.
const server = "127.0.0.1,1";
const password = "NonSiRilegge";

// Rule: a database is added beside the stations, its provider already chosen
// and shown by its label; a connection string that is none is refused with the
// server's message in the page's language, a connection that does not answer
// says so before it is saved, and once saved it stands in the column with its
// place and its state, its window showing everything but the password, which is
// nowhere on the page. It is removed only after asking. It is removed at the
// end, and named per browser, because both browsers share one installation.
// Risk: a password shown back on screen, a typing mistake kept until the next
// apply, a connection gone at one click, or a database that does not answer
// found out only by a station that stops.
test("a database is tried, added and removed beside the stations", async ({ page, browserName }) => {
  const name = `E2E_${browserName.toUpperCase()}`;

  await signIn(page);
  const databases = page.getByRole("complementary", { name: text("databases.title") });
  await expect(databases).toBeVisible();
  const provider = (await readCatalog(page)).providers[0];

  await databases.getByRole("button", { name: text("databases.add") }).click();
  const add = page.getByRole("dialog", { name: text("databases.add") });
  await add.getByLabel(text("databases.name"), { exact: true }).fill(name);
  await expect(add.getByLabel(text("databases.provider"))).toHaveValue(provider.name);
  await expect(add.getByLabel(text("databases.provider")).locator("option:checked")).toHaveText(pieceShown(provider.label));
  await add.getByRole("radio", { name: text("databases.value") }).check({ force: true });
  await add.getByRole("textbox", { name: text("databases.value") }).fill(malformed);
  await add.getByRole("button", { name: text("databases.save") }).click();
  await expect(add.getByText(text("credentials.valueMalformed"))).toBeVisible();

  await add.getByRole("radio", { name: text("databases.byFields") }).check({ force: true });
  await add.getByLabel(text("databases.server"), { exact: true }).fill(server);
  await add.getByRole("textbox", { name: text("databases.database"), exact: true }).fill("Plant");
  await add.getByLabel(text("databases.login"), { exact: true }).fill("writer");
  await add.getByLabel(text("databases.password"), { exact: true }).fill(password);
  await add.getByRole("button", { name: text("databases.test") }).click();
  await expect(add.getByText(text("databases.standing.Unreachable"), { exact: true })).toBeVisible();
  await add.getByRole("button", { name: text("databases.save") }).click();
  await expect(add).toHaveCount(0);

  const row = databases.getByRole("listitem").filter({ has: page.getByRole("button", { name, exact: true }) });
  await expect(row.getByText(`${server} / Plant`)).toBeVisible();
  await expect(row.getByText(text("databases.standing.Unreachable"), { exact: true })).toBeVisible();

  await row.getByRole("button", { name, exact: true }).click();
  const kept = page.getByRole("dialog", { name });
  await expect(kept.getByLabel(text("databases.server"), { exact: true })).toHaveValue(server);
  await expect(kept.getByLabel(text("databases.password"), { exact: true })).toHaveValue("");
  await expect(page.locator("body")).not.toContainText(password);

  await kept.getByRole("button", { name: text("databases.remove") }).click();
  const dialog = page.getByRole("dialog", { name: text("databases.removeTitle", { name }) });
  await expect(dialog.getByRole("button", { name: text("stations.cancel") })).toBeFocused();
  await dialog.getByRole("button", { name: text("databases.remove") }).click();
  await expect(kept).toHaveCount(0);
  await expect(row).toHaveCount(0);
});
