import type { Page } from "@playwright/test";
import { expect, firstPieces, searchWith, serveSearch, signIn, signInAsNew, test, text, transactionRow, fromPersonMenu, openAudit, eachPage } from "./studio";

// The screens the page is used on. A browser zoomed to 200% lays the page out
// as a viewport half as wide with twice the pixels, which is what the zoomed
// ones are here; 3840 at 200% lays out as 1920 at 100%.
const screens = [
  { name: "phone", viewport: { width: 390, height: 844 }, deviceScaleFactor: 3 },
  { name: "tablet", viewport: { width: 768, height: 1024 }, deviceScaleFactor: 2 },
  { name: "1920", viewport: { width: 1920, height: 1080 }, deviceScaleFactor: 1 },
  { name: "1920 at 200%", viewport: { width: 960, height: 540 }, deviceScaleFactor: 2 },
  { name: "2560", viewport: { width: 2560, height: 1440 }, deviceScaleFactor: 1 },
  { name: "2560 at 200%", viewport: { width: 1280, height: 720 }, deviceScaleFactor: 2 },
  { name: "3840", viewport: { width: 3840, height: 2160 }, deviceScaleFactor: 1 },
];

// What is wrong with the layout as it stands: the page scrolling sideways,
// a text smaller than the smallest size of the hierarchy (Label, 0.8125rem),
// or a text cut by a box that hides what overflows, unless that box cuts it
// on purpose with an ellipsis or a count of lines. A box that scrolls is not
// a cut: what overflows it is reached by scrolling.
function layoutProblems(): string[] {
  const problems: string[] = [];
  const root = document.documentElement;
  if (root.scrollWidth > root.clientWidth + 1) {
    problems.push(`the page scrolls sideways: ${root.scrollWidth}px in ${root.clientWidth}px`);
  }
  const smallest = parseFloat(getComputedStyle(root).fontSize) * 0.8125 - 0.01;
  const hides = (value: string) => value === "hidden" || value === "clip";
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node !== null; node = walker.nextNode()) {
    const words = node.textContent?.trim() ?? "";
    const holder = node.parentElement;
    if (words === "" || holder === null || holder.closest("script, style, option, .sr-only") !== null) {
      continue;
    }
    const range = document.createRange();
    range.selectNodeContents(node);
    const rect = range.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0 || getComputedStyle(holder).visibility !== "visible") {
      continue;
    }
    const shown = words.slice(0, 40);
    if (parseFloat(getComputedStyle(holder).fontSize) < smallest) {
      problems.push(`text under 0.8125rem (${getComputedStyle(holder).fontSize}): "${shown}"`);
    }
    for (let box: Element | null = holder; box !== null && box !== document.body; box = box.parentElement) {
      const style = getComputedStyle(box);
      const sideways = hides(style.overflowX);
      const downwards = hides(style.overflowY);
      if (!sideways && !downwards) {
        continue;
      }
      const edge = box.getBoundingClientRect();
      const cut =
        (sideways && (rect.left < edge.left - 1 || rect.right > edge.right + 1)) || (downwards && (rect.top < edge.top - 1 || rect.bottom > edge.bottom + 1));
      const meant = style.textOverflow === "ellipsis" || style.getPropertyValue("-webkit-line-clamp") !== "none";
      if (cut && !meant) {
        problems.push(`text cut by its box: "${shown}"`);
      }
      break;
    }
  }
  return problems;
}

async function check(page: Page, where: string, problems: string[]) {
  // The fonts arrive after the first layout, and change it.
  await page.evaluate(() => document.fonts.ready);
  problems.push(...(await page.evaluate(layoutProblems)).map((problem) => `${where}: ${problem}`));
}

for (const screen of screens) {
  test.describe(`on a screen of ${screen.name}`, () => {
    test.use({ viewport: screen.viewport, deviceScaleFactor: screen.deviceScaleFactor });

    // Rule: on a phone, a tablet and the screens of 1920, 2560 and 3840
    // pixels, at 100% and zoomed to 200%, no page the founder or an auditor
    // opens scrolls sideways, shows a text under the smallest size of the
    // hierarchy, or cuts a text except where it is cut on purpose with an
    // ellipsis or a count of lines. Measured on the real studio and its
    // fonts, not on pictures, which differ from one system to the next.
    // Risk: a page that works on the screen it was drawn on and breaks on a
    // phone, on a 4K panel or for somebody who zooms to read it.
    test("the pages fit, with no text too small or cut", async ({ page }, testInfo) => {
      const problems: string[] = [];
      await page.goto("/");
      await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
      await check(page, "sign in", problems);

      await signIn(page);
      const tile = page.getByRole("link", { name: "Linea1", exact: true });
      await expect(tile).toBeVisible();
      await check(page, "stations", problems);

      const { controller } = await firstPieces(page);
      const found = searchWith(controller.name);
      await serveSearch(page, found);
      await page.getByRole("button", { name: text("stations.add") }).click();
      const adding = page.getByRole("dialog", { name: text("stations.new") });
      await expect(adding.getByRole("button", { name: found.devices[0].model ?? "" })).toBeVisible();
      await check(page, "new station", problems);
      await adding.getByRole("button", { name: text("compare.close") }).click();
      await expect(adding).toHaveCount(0);

      await tile.click();
      await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
      await check(page, "station", problems);
      await transactionRow(page, "Workability").click();
      await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toBeVisible();
      await check(page, "transaction", problems);

      await eachPage(page, async (name) => {
        await page.waitForLoadState("networkidle");
        await check(page, name, problems);
      });

      await fromPersonMenu(page, "access.signOut");
      await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
      await signInAsNew(page, `Screens-${testInfo.project.name}`, "an auditor's password long enough", "Auditor");
      await openAudit(page, "nav.auditLogTab");
      await page.waitForLoadState("networkidle");
      await check(page, "audit", problems);

      expect(problems).toEqual([]);
    });
  });
}

// Rule: in a window just wide enough for the actions to stand beside a page's
// title, the title keeps at least 20rem: actions that would leave it less go
// under it. Tried on a station's page, which has the most of them. Risk: a
// station's name and address running down the page a letter a line in half a
// screen, squeezed by the buttons.
test("a station's name keeps its room beside the buttons in a small window", async ({ page }) => {
  await page.setViewportSize({ width: 640, height: 900 });
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  const name = page.getByRole("heading", { name: "Linea1", level: 2 });
  await expect(page.getByRole("button", { name: text("settings.open") })).toBeVisible();
  expect((await name.boundingBox())?.width).toBeGreaterThanOrEqual(320);
});
