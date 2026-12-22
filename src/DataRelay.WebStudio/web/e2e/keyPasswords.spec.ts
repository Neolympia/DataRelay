import { expect, founder, signIn, test, text } from "./studio";

// Rule: on the Backup page, the Administrator on the computer
// DataRelay runs on sees the data key's passwords as off with the button
// enabled; turning it on asks for the account's own password once, then the
// page says it is on, and turning it off the same way brings it back to off.
// Risk: a key put under passwords without the administrator proving who they
// are, or a page that keeps saying off after it is on (or the reverse), so
// nobody knows whether a restart will wait for a password. The same with
// DPAPI (Windows) and with a handed-over key (elsewhere), which protects the
// data key as DPAPI does.
test("the data key is put under the administrators' passwords and taken out again", async ({ page }) => {
  await signIn(page);
  await page.getByRole("button", { name: text("nav.backup") }).click();
  await expect(page.getByRole("heading", { name: text("keyPasswords.title") })).toBeVisible();
  await expect(page.getByText(text("keyPasswords.stateOff"))).toBeVisible();

  await page.getByRole("button", { name: text("keyPasswords.turnOn") }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog.getByRole("heading", { name: text("keyPasswords.turnOnTitle") })).toBeVisible();
  await dialog.getByLabel(text("keyPasswords.ownPassword")).fill(founder.password);
  await dialog.getByRole("button", { name: text("keyPasswords.turnOn") }).click();
  await expect(page.getByText(text("keyPasswords.stateOn"))).toBeVisible();

  await page.getByRole("button", { name: text("keyPasswords.turnOff") }).click();
  await expect(dialog.getByRole("heading", { name: text("keyPasswords.turnOffTitle") })).toBeVisible();
  await dialog.getByLabel(text("keyPasswords.ownPassword")).fill(founder.password);
  await dialog.getByRole("button", { name: text("keyPasswords.turnOff") }).click();
  await expect(page.getByText(text("keyPasswords.stateOff"))).toBeVisible();
});
