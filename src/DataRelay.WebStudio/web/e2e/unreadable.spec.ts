import { expect, signIn, test, text, personMenu, openAudit } from "./studio";

// Rule: a tab whose first read fails - the databases, the data key's
// passwords, the audit copy - says that DataRelay did not answer or refused,
// instead of staying empty. Risk: an administrator who takes an empty tab for
// no databases kept, or for passwords and a copy that are off.
test("a tab whose first read fails says so", async ({ page }) => {
  await signIn(page);
  await expect(personMenu(page)).toBeVisible();
  for (const [address, open] of [
    ["/api/credentials", () => page.getByRole("button", { name: text("nav.stations") }).click()],
    ["/api/key-passwords", () => page.getByRole("button", { name: text("nav.backup") }).click()],
    ["/api/audit-copy", () => openAudit(page, "nav.auditCopyTab")],
  ] as const) {
    await page.route(address, (route) => route.fulfill({ status: 500, body: "" }));
    await page.goto("/");
    await open();
    await expect(page.getByText(text("network.notRead"))).toBeVisible();
    await page.unroute(address);
  }
});
