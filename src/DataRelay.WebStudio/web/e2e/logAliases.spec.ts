import { expect, signIn, test, text, openAudit } from "./studio";

// Rule: the administrator has the log aliases tab, which says before anything
// is sent that a translation is recorded, and gives pasted lines back whole,
// saying when no alias in them is known; tried with one line holding an alias
// no installation has, since a known alias needs the data key, which the
// browser tests cannot use. Risk: a tab the administrator cannot reach, a
// request the server refuses for a missing header, or lines that vanish when
// nothing is known.
test("the log aliases tab gives pasted lines back and says none was known", async ({ page }) => {
  const line = "Station alias-00000000 down";
  await signIn(page);
  await openAudit(page, "nav.logAliasesTab");

  await expect(page.getByText(text("logAliases.recorded"))).toBeVisible();
  await page.getByLabel(text("logAliases.textLabel")).fill(line);
  await page.getByRole("button", { name: text("logAliases.translate") }).click();

  const result = page.getByRole("region", { name: text("logAliases.result") });
  await expect(result.getByText(text("logAliases.noneToldBack"))).toBeVisible();
  await expect(result.locator("pre")).toHaveText(line);
});
