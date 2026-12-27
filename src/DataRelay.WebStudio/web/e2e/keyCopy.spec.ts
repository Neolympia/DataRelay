import { expect, founder, signIn, test, text } from "./studio";

const password = "Forno linea 3: pressa ferma!";

// Rule: on the Backup page the key copy's password rules are listed as it is
// typed and the export stays shut until every one is met, the password is typed
// twice the same and the owner's own is typed too; the copy then downloads
// under the computer's name as a .drkey file, and the page stops asking for
// one. Risk: a copy written under a password that breaks the rules, the key
// taken from a session left open, or a copy the page keeps asking for, so
// nobody can tell whether the key is safe.
test("a key copy is exported from the Backup page", async ({ page }) => {
  await signIn(page);
  await page.getByRole("button", { name: text("nav.backup") }).click();
  const exportButton = page.getByRole("button", { name: text("keyCopy.export") });
  // The snapshot has a password pair of its own on the same page.
  const form = page.locator("form", { has: page.getByRole("heading", { name: text("keyCopy.export") }) });

  await form.getByLabel(text("access.password"), { exact: true }).fill("short");
  await form.getByLabel(text("access.repeatPassword")).fill("short");
  const rules = form.getByRole("list", { name: text("copyPassword.rules") });
  await expect(rules.getByText(`✗ ${text("copyPassword.rule.tooShort", { min: 15 })}`)).toBeVisible();
  await expect(exportButton).toBeDisabled();

  await form.getByLabel(text("access.password"), { exact: true }).fill(password);
  await expect(exportButton).toBeDisabled();
  await form.getByLabel(text("access.repeatPassword")).fill(password);
  await expect(rules.getByText("✗")).toHaveCount(0);
  await expect(exportButton).toBeDisabled();
  await form.getByLabel(text("keyPasswords.ownPassword")).fill(founder.password);

  const downloading = page.waitForEvent("download");
  await exportButton.click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(/^DataRelay-.+-\d{4}-\d{2}-\d{2}\.drkey$/);
  await expect(page.getByText(text("keyCopy.exported", { file: download.suggestedFilename() }))).toBeVisible();
  await expect(page.getByText(text("keyCopy.neverCopied"))).toHaveCount(0);
  await expect(page.getByText(text("keyCopy.copyStale"))).toHaveCount(0);
});
