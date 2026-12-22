import { expect, test, text } from "./studio";

// Rule: the first opening in a tab shows the start's mark over the page,
// which then shows by itself; a reload in the same tab shows the page with
// no mark. Risk: a mark that stays over the page, or one paid at every
// reload by somebody who works in the studio all day.
test("the start's mark plays once in a tab", async ({ page }) => {
  const mark = page.locator("[data-boot-mark]");
  await page.goto("/");
  await expect(mark).toBeVisible();
  await expect(mark).toHaveCount(0);
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();

  await page.reload();
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();
  expect(await mark.count()).toBe(0);
});
