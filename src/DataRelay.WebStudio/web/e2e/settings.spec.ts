import type { Page } from "@playwright/test";
import type { ProtectionLevel } from "../src/catalog";
import type { Key } from "../src/i18n/en";
import { expect, firstPieces, newStation, pieceShown, signIn, studioHeaders, test, text, withStation } from "./studio";

// Rule: a new station offers the controllers of the server's catalog by
// their labels, starting on the first, and asks for the PLC's address under
// the label of the protocol that reaches it; a name another station has is
// refused with the server's own reason. Tried on the dialog against the
// demo station, with the pieces read from the catalog. Risk: a page offering a controller the server does not have,
// or a refusal shown as a bare status.
test("a new station offers the catalog's controllers and says why a name is refused", async ({ page }) => {
  await signIn(page);
  const adding = await newStation(page);
  const controller = adding.getByRole("radiogroup", { name: text("stations.controller") });
  const { known, controller: first, address } = await firstPieces(page);

  await expect(controller.getByRole("radio", { name: pieceShown(first.label) })).toBeChecked();
  await expect(controller.getByRole("radio")).toHaveCount(known.controllers.length);
  for (const each of known.controllers) {
    await expect(controller.getByRole("radio", { name: pieceShown(each.label) })).toBeVisible();
  }
  await expect(adding.getByLabel(address)).toBeVisible();

  await adding.getByLabel(text("stations.name")).fill("Linea1");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(adding).toContainText(text("config.edit.nameTaken", { name: "Linea1", file: "linea1.sealed" }));
});

// Each browser works on a station of its own, created here and deleted at
// the end, so the demo station the other tests share is never changed.
async function createStation(page: Page, name: string) {
  await signIn(page);
  const adding = await newStation(page);
  await adding.getByLabel(text("stations.name")).fill(name);
  await adding.getByLabel((await firstPieces(page)).address).fill("10.0.5.98");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(page.getByRole("heading", { name, level: 2 })).toBeVisible();
}

// From the station's page: deleting is the last section of its settings.
async function deleteStation(page: Page, name: string) {
  await openSettings(page).click();
  await page.getByRole("button", { name: text("station.delete") }).click();
  const deleting = page.getByRole("dialog", { name: text("station.deleteTitle", { name }) });
  await deleting.getByLabel(text("change.reason")).fill("Test station");
  await deleting.getByRole("button", { name: text("station.delete") }).click();
  await expect(page).toHaveURL(/#\/stations$/);
}

const setting = (page: Page, key: Parameters<typeof text>[0]) => page.getByLabel(text(key), { exact: true });

const pieceSetting = (page: Page, label: string) => page.getByLabel(label, { exact: true });

// An address the protocol completed keeps the host typed and is no longer
// the bare host.
async function expectCompleted(page: Page, address: string, typed: string) {
  await expect(pieceSetting(page, address)).toHaveValue(new RegExp(typed.replaceAll(".", "\\.")));
  await expect(pieceSetting(page, address)).not.toHaveValue(typed);
}

// Exact, because these stations' names start with the same word: while the
// page is still leaving a station's settings, a partial match finds the button
// back to the station, and clicking it does nothing.
const openSettings = (page: Page) => page.getByRole("button", { name: text("settings.open"), exact: true });

const levelTexts: Record<ProtectionLevel, Key> = { Standard: "protection.standard", High: "protection.high", Highest: "protection.highest" };

const leaving = (page: Page) => page.getByRole("dialog", { name: text("leave.title") });

// Rule: a new station's settings show the address it was created with and
// propose 2000/10000/2000 ms as timeouts, which are no change to lose but
// are one to save; a number that is not a whole one is named and cannot be
// saved; an address typed bare shows, once saved, as the server completed
// it, with nothing left to save; a choice of the protocol's section, when it
// offers one, shows beside each value how well it protects the link where
// the protocol says it, and is saved too (left out when it offers none);
// what is saved is there after a reload. The
// pieces are the catalog's first controller and its protocol.
// Leaving with changes not saved asks first. Risk: settings that look saved
// but are not, a station refused whole for a half-typed number, or a
// question asked about values nobody typed.
test("a station's settings are changed and saved", async ({ page, browserName }) => {
  const name = `Settings_${browserName}`;
  const save = page.getByRole("button", { name: text("prog.save") });
  await createStation(page, name);
  const { controller, address, choice } = await firstPieces(page);

  await openSettings(page).click();
  await expectCompleted(page, address, "10.0.5.98");
  await expect(setting(page, "stations.controller")).toHaveValue(controller.name);
  await expect(setting(page, "settings.readMs")).toHaveValue("2000");
  await expect(setting(page, "settings.executeMs")).toHaveValue("10000");
  await expect(setting(page, "settings.writeMs")).toHaveValue("2000");
  await expect(page.getByText(text("settings.timeoutsProposed"))).toBeVisible();
  await expect(save).toBeEnabled();
  await page.getByRole("button", { name: `‹ ${name}` }).click();
  await expect(leaving(page)).toHaveCount(0);
  await openSettings(page).click();

  // The database the terminal set, spelled as a station names it.
  const database = page.getByRole("combobox", { name: text("settings.credential"), exact: true });
  await expect(database).toHaveValue("");
  const offered = database.locator("option").filter({ hasText: /^demodb$/i });
  await expect(offered).toHaveCount(1);
  const named = (await offered.getAttribute("value")) ?? "";
  await database.selectOption(named);
  await setting(page, "settings.readMs").fill("1.5");
  await expect(page.getByText(text("settings.notWhole"))).toBeVisible();
  await expect(save).toBeDisabled();
  await setting(page, "settings.readMs").fill("1500");
  const choiceField = choice && pieceSetting(page, pieceShown(choice.label));
  const shown = choiceField && (await choiceField.inputValue());
  const chosen = choice?.choices.find((each) => each !== shown);
  for (const each of choice?.choices ?? []) {
    const level = choice?.protection?.[each];
    if (choiceField && level) {
      await expect(choiceField.locator(`option[value="${each}"]`)).toHaveText(`${each} · ${text(levelTexts[level])}`);
    }
  }
  if (choiceField && chosen) {
    await choiceField.selectOption(chosen);
  }
  await pieceSetting(page, address).fill("10.0.5.97");

  await page.getByRole("button", { name: `‹ ${name}` }).click();
  await leaving(page)
    .getByRole("button", { name: text("leave.stay") })
    .click();
  await save.click();
  await expectCompleted(page, address, "10.0.5.97");
  await expect(page.getByText(text("prog.unsaved"))).toHaveCount(0);
  await expect(save).toBeDisabled();

  await page.reload();
  await expect(database).toHaveValue(named);
  await expect(setting(page, "settings.readMs")).toHaveValue("1500");
  if (choiceField && chosen) {
    await expect(choiceField).toHaveValue(chosen);
  }
  await expect(page.getByText(text("settings.timeoutsHint"))).toBeVisible();
  await expect(save).toBeDisabled();

  await page.getByRole("button", { name: `‹ ${name}` }).click();
  await deleteStation(page, name);
});

// Rule: settings saved after somebody else has changed the station are
// refused, saying why in words, and leave the other's change in the file;
// opened again, the station shows it and can be changed. The other's save is
// made through the API. Risk: the last of two people to save undoes the
// other's work unseen, or a refusal nobody can read.
test("settings of a station changed meanwhile are not saved", async ({ page, browserName }) => {
  const name = `Meanwhile_${browserName}`;
  await withStation(page, name, "10.0.5.96", async () => {
    const path = `/api/stations/${name.toLowerCase()}`;
    const save = page.getByRole("button", { name: text("prog.save") });
    await page.reload();
    await page.getByRole("link", { name, exact: true }).click();
    await openSettings(page).click();
    await setting(page, "settings.readMs").fill("1500");

    const read = (await (await page.request.get(path, { headers: await studioHeaders(page) })).json()) as { offline: string };
    const theirs = { ...(JSON.parse(read.offline) as object), timeouts: { readMs: 1700, executeMs: 10000, writeMs: 2000 } };
    expect((await page.request.put(path, { headers: await studioHeaders(page), data: theirs })).ok()).toBe(true);
    await save.click();
    await expect(page.getByRole("alert").filter({ hasText: text("config.edit.changedMeanwhile") })).toBeVisible();

    await page.getByRole("button", { name: `‹ ${name}` }).click();
    await leaving(page)
      .getByRole("button", { name: text("leave.leave") })
      .click();
    await expect(openSettings(page)).toBeVisible();
    await page.reload();
    await openSettings(page).click();
    await expect(setting(page, "settings.readMs")).toHaveValue("1700");
    await setting(page, "settings.readMs").fill("1800");
    await save.click();
    await expect(page.getByText(text("prog.unsaved"))).toHaveCount(0);
    await expect(save).toBeDisabled();
  });
});

// Rule: the server's problems with the saved settings show beside the field
// they are about. Risk: a station that cannot be applied with nothing on its
// settings page saying which field is wrong.
test("a setting the server refuses is shown beside its field", async ({ page, browserName }) => {
  const name = `Refused_${browserName}`;
  await createStation(page, name);
  await openSettings(page).click();

  await setting(page, "settings.concurrency").fill("0");
  await page.getByRole("button", { name: text("prog.save") }).click();

  await expect(setting(page, "settings.concurrency")).toHaveAttribute("aria-invalid", "true");
  await expect(page.getByText("Must be at least 1.")).toBeVisible();

  await page.getByRole("button", { name: `‹ ${name}` }).click();
  await deleteStation(page, name);
});

// Rule: when the page cannot show the fields of how a station reaches its
// PLC, its settings say why: the catalog could not be read, or it does not
// offer the protocol the file names; the address field is not offered.
// Tried with the catalog answered by the test, after the station is created
// with the real one. Risk: the PLC's fields vanishing from the settings
// without a word, so the person thinks the station has none.
test("the settings say why the PLC's fields are not shown", async ({ page, browserName }) => {
  const name = `Unshown_${browserName}`;
  await createStation(page, name);
  const { known: real, address } = await firstPieces(page);

  for (const [answer, reason] of [
    [{ status: 500, body: "" }, "settings.plcNoCatalog"],
    [{ json: { ...real, protocols: [] } }, "settings.plcUnknown"],
  ] as const) {
    await page.route("/api/catalog", (route) => route.fulfill(answer));
    await page.reload();
    await openSettings(page).click();
    await expect(page.getByText(text(reason))).toBeVisible();
    await expect(pieceSetting(page, address)).toHaveCount(0);
    await page.unroute("/api/catalog");
    await page.getByRole("button", { name: `‹ ${name}` }).click();
  }

  await page.reload();
  await deleteStation(page, name);
});
