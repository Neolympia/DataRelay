import type { Page, TestInfo } from "@playwright/test";
import { alterNewestAuditEntry } from "./installation.mjs";
import { expect, founder, signIn, signInAsNew, studioHeaders, test, text, personMenu, fromPersonMenu, openAudit } from "./studio";

// The audit's entries: the items of its days that carry an action, not the changes in them.
const entries = (page: Page) => page.getByRole("listitem").filter({ has: page.getByRole("heading") });

const password = "an auditor's password long enough";

async function signInAsAuditor(page: Page, testInfo: TestInfo): Promise<string> {
  const name = `Auditor-${testInfo.project.name}`;
  await signInAsNew(page, name, password, "Auditor");
  return name;
}

// Rule: the audit log is a page of its own, under the Audit tab, for whoever
// may read it - the auditor, the administrator, the owner - and of nobody
// below them: an integrator has no Audit tab and the server refuses them the
// log; it opens with the whole chain checked, lists the newest entry first
// with who acted, and narrows to the action and actor the auditor asks for.
// Risk: the people who change the plant reading or hiding the record of what
// they did, a log shown without saying whether it holds, or a filter that
// the page drops on the way to the server.
test("the auditor reads the log, checked, and narrows it", async ({ page }, testInfo) => {
  await signInAsNew(page, `Integrator-${testInfo.project.name}`, password, "Integrator");
  await expect(personMenu(page)).toBeVisible();
  await expect(page.getByRole("banner").getByRole("button", { name: text("nav.auditGroup"), exact: true })).toHaveCount(0);
  expect((await page.request.get("/api/audit", { headers: await studioHeaders(page) })).status()).toBe(403);
  await fromPersonMenu(page, "access.signOut");
  // Signed out for good before the next sign-in navigates: a navigation
  // could otherwise cut the sign-out short and land on the founder's session.
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();

  const auditor = await signInAsAuditor(page, testInfo);
  await openAudit(page, "nav.auditLogTab");
  await expect(page).toHaveURL(/#\/audit$/);
  await expect(page.getByText(/^The chain is intact: \d+ entries/)).toBeVisible();

  const newest = entries(page).first();
  await expect(newest.getByRole("heading", { name: text("audit.action.SignedIn") })).toBeVisible();
  await expect(newest.getByText(`${auditor} · `, { exact: false })).toBeVisible();

  await page.getByRole("combobox", { name: text("audit.action") }).selectOption("AccountCreated");
  await page.getByLabel(text("audit.actor")).fill(founder.name);
  await page.getByRole("button", { name: text("audit.search"), exact: true }).click();
  const created = entries(page).filter({ hasText: auditor });
  await expect(created.getByRole("heading", { name: text("audit.action.AccountCreated") })).toBeVisible();
  await expect(page.getByRole("heading", { name: text("audit.action.SignedIn") })).toHaveCount(0);
});

// Rule: pointing at a change's name in a closed row gives the field as the log
// writes it, though the button that opens the row is stretched over it. Risk:
// two fields the reader's words call alike, which the auditor cannot tell apart.
test("a change's name gives the field as the log writes it", async ({ page }, testInfo) => {
  const auditor = await signInAsAuditor(page, testInfo);
  await openAudit(page, "nav.auditLogTab");
  await page.getByRole("combobox", { name: text("audit.action") }).selectOption("AccountCreated");
  await page.getByRole("button", { name: text("audit.search"), exact: true }).click();

  // Refused while anything lies between the pointer and the name.
  await entries(page).filter({ hasText: auditor }).getByTitle("Role", { exact: true }).hover({ timeout: 5000 });
});

// Rule: a change made through the MCP server shows in the log with the
// service account, its key's id and "via MCP", so the auditor tells it apart
// from a person and from the same key on the API. Risk: an AI's change read
// as a person's, or as an ordinary integration's, by whoever audits it.
test("a change made through MCP is shown as made via MCP", async ({ page }, testInfo) => {
  const service = `Assistant-${testInfo.project.name}`;
  await signIn(page);
  await expect(personMenu(page)).toBeVisible();
  // Made once per browser: the second run finds it already there.
  const made = await page.request.post("/api/users/services", { headers: await studioHeaders(page), data: { name: service, role: "Administrator" } });
  expect([200, 409]).toContain(made.status());
  // The service manages only the accounts below it, so its key goes to one of those.
  const line = `${service}-line`;
  expect([200, 409]).toContain((await page.request.post("/api/users/services", { headers: await studioHeaders(page), data: { name: line } })).status());
  const created = await page.request.post(`/api/users/${service}/keys`, { headers: await studioHeaders(page), data: { label: "e2e" } });
  expect(created.status()).toBe(200);
  const { id, key } = (await created.json()) as { id: string; key: string };
  const call = await page.request.post("/mcp", {
    headers: { Authorization: `Bearer ${key}`, Accept: "application/json, text/event-stream" },
    data: { jsonrpc: "2.0", id: 1, method: "tools/call", params: { name: "create_api_key", arguments: { name: line, label: "made via MCP" } } },
  });
  expect(call.status()).toBe(200);
  await fromPersonMenu(page, "access.signOut");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();

  await signInAsAuditor(page, testInfo);
  await openAudit(page, "nav.auditLogTab");
  await page.getByRole("combobox", { name: text("audit.action") }).selectOption("KeyCreated");
  await page.getByLabel(text("audit.actor")).fill(service);
  await page.getByRole("button", { name: text("audit.search"), exact: true }).click();
  const newest = entries(page).first();
  await expect(newest.getByRole("heading", { name: text("audit.action.KeyCreated") })).toBeVisible();
  await expect(newest.getByText(text("audit.via.mcp", { id }), { exact: true })).toBeVisible();
});

// Rule: an entry whose text was changed after it was written is marked where
// it stands and counted above the list, and the check of the chain names the
// place it is broken, however small the change. Risk: an altered entry read
// as evidence because nothing on the page sets it apart.
test("an entry edited in the file is shown as altered", async ({ page }, testInfo) => {
  const auditor = await signInAsAuditor(page, testInfo);
  await openAudit(page, "nav.auditLogTab");
  await expect(page.getByText(/^The chain is intact/)).toBeVisible();

  const restore = alterNewestAuditEntry(`"name":"${auditor}"`, `"name":"${auditor.replace("Auditor", "Mallory")}"`);
  try {
    await page.reload();
    await expect(page.getByRole("alert").filter({ hasText: /^The chain is broken in 1 place\./ })).toBeVisible();
    await expect(page.getByRole("alert").filter({ hasText: /^1 entry shown was changed after it was written\./ })).toBeVisible();
    const altered = entries(page).filter({ hasText: "Mallory" });
    await expect(altered.getByText(text("audit.altered"))).toBeVisible();
    await expect(page.getByText(text("audit.altered"))).toHaveCount(1);
  } finally {
    restore();
  }
});
