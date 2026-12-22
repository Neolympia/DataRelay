import { expect, signIn, test, text, fromPersonMenu } from "./studio";

const password = "Forno linea 3: pressa ferma!";

// Rule: a snapshot downloads without a password, or under one that meets the
// rules, and stops the page asking for one; restoring one under a password
// asks first, refuses it without its password with its own message, and with
// the password shows what the file holds and asks for a restart, on the other
// pages too, whose notice leads back to the Backup page; discarding it takes
// all that away. Risk: a snapshot nobody can restore, a data folder replaced
// without a word, or a restore forgotten until the next blackout.
test("a snapshot is taken, waits for a restart, and can be discarded", async ({ page }) => {
  await signIn(page);
  await page.getByRole("button", { name: text("nav.backup"), exact: true }).click();
  const exportButton = page.getByRole("button", { name: text("snapshot.export") });
  // The key copy has a password pair of its own on the same page.
  const form = page.locator("form", { has: page.getByRole("heading", { name: text("snapshot.export") }) });

  await expect(exportButton).toBeEnabled();
  await form.getByLabel(text("access.password"), { exact: true }).fill("short");
  await expect(exportButton).toBeDisabled();
  await form.getByLabel(text("access.repeatPassword")).fill(password);
  await form.getByLabel(text("access.password"), { exact: true }).fill(password);

  const downloading = page.waitForEvent("download");
  await exportButton.click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(/^DataRelay-.+-\d{4}-\d{2}-\d{2}\.drsnapshot$/);
  await expect(page.getByText(text("snapshot.exported", { file: download.suggestedFilename() }))).toBeVisible();
  await expect(page.getByText(text("snapshot.neverMade"))).toHaveCount(0);
  await expect(page.getByText(text("snapshot.stale"))).toHaveCount(0);

  await page.getByLabel(text("snapshot.file")).setInputFiles(await download.path());
  const restore = page.getByRole("button", { name: text("snapshot.import") });
  const dialog = page.getByRole("dialog", { name: text("snapshot.importTitle") });

  await restore.click();
  await dialog.getByRole("button", { name: text("snapshot.import") }).click();
  await expect(page.getByText(text("snapshot.passwordNeeded"))).toBeVisible();

  await page.getByLabel(text("snapshot.filePassword")).fill(password);
  await restore.click();
  await dialog.getByRole("button", { name: text("snapshot.import") }).click();
  await expect(page.getByText(text("snapshot.restartPending"))).toBeVisible();

  await fromPersonMenu(page, "nav.account");
  await expect(page.getByText(text("snapshot.restartPending"))).toBeVisible();

  await page.getByRole("button", { name: text("snapshot.restartPendingOpen") }).click();
  await page.getByRole("button", { name: text("snapshot.cancel") }).click();
  await expect(page.getByText(text("snapshot.restartPending"))).toHaveCount(0);
});
