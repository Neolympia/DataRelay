import { expect, signIn, test, text, openAudit } from "./studio";

// Rule: the administrator has the audit copy tab, which says the log is not
// being copied on a fresh installation, proposes the usual port, and refuses
// a host that is no name with the server's message in the page's language.
// Nothing valid is saved: both browsers share one installation. Risk: a tab
// the administrator cannot reach, a status that claims a copy nobody set up,
// or a refusal shown as a bare code.
test("the audit copy tab says the copy is off and refuses a wrong host", async ({ page }) => {
  await signIn(page);
  await openAudit(page, "nav.auditCopyTab");

  await expect(page.getByText(text("auditCopy.state.Off"))).toBeVisible();
  await expect(page.getByLabel(text("auditCopy.portLabel"))).toHaveValue("6514");
  await expect(page.getByRole("button", { name: text("auditCopy.stop") })).toHaveCount(0);

  await page.getByLabel(text("auditCopy.hostLabel")).fill("not a host!");
  await page.getByRole("button", { name: text("auditCopy.save") }).click();
  await expect(page.getByText(text("auditCopy.host"))).toBeVisible();
  await expect(page.getByText(text("auditCopy.state.Off"))).toBeVisible();
});
