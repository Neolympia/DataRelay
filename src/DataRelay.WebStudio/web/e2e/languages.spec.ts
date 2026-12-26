import german from "../src/i18n/de";
import italian from "../src/i18n/it";
import { expect, test, text } from "./studio";

// Rule: a page opens in the language chosen on this browser from its first
// screen, and fetches the file of that language alone, never the others.
// Risk: a page that carries every language to every reader, or one that
// flashes English, or stays in it, for a reader who chose another.
test("a page opens in the language chosen and fetches only that one", async ({ page }) => {
  const fetched: string[] = [];
  page.on("request", (request) => fetched.push(new URL(request.url()).pathname));
  await page.addInitScript(() => localStorage.setItem("datarelay.language", "it"));

  await page.goto("/");
  await expect(page.getByRole("heading", { name: italian["access.signIn"] as string })).toBeVisible();
  const languages = fetched.filter((path) => /^\/assets\/(de|es|it|ja|zh)-[\w-]+\.js$/.test(path));
  expect(languages.map((path) => path.slice("/assets/".length, path.indexOf("-")))).toEqual(["it"]);
});

// Rule: the document says the language chosen as soon as it is loaded, before
// that language's file has come. Risk: the browser, which reads it then, takes
// an Italian page for an English one and offers to translate it.
test("the document says its language before its texts arrive", async ({ page }) => {
  let deliver = () => {};
  const held = new Promise<void>((resolve) => (deliver = resolve));
  await page.route(/\/assets\/it-[\w-]+\.js$/, async (route) => {
    await held;
    await route.continue();
  });
  await page.addInitScript(() => localStorage.setItem("datarelay.language", "it"));

  // Not "load", which Firefox holds back while a module is still coming.
  await page.goto("/", { waitUntil: "domcontentloaded" });
  await expect(page.locator("html")).toHaveAttribute("lang", "it");
  await expect(page.getByRole("heading")).toHaveCount(0);

  deliver();
  await expect(page.getByRole("heading", { name: italian["access.signIn"] as string })).toBeVisible();
});

// Rule: a language whose file does not arrive leaves the page in the one it
// shows, and the picker says so; chosen again once the file arrives, it is
// shown. Risk: a choice silently ignored, or a page left without texts.
test("a language whose file does not arrive is said, and can be chosen again", async ({ page }) => {
  await page.route(/\/assets\/de-[\w-]+\.js$/, (route) => route.abort());
  await page.goto("/");
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();

  await page.getByRole("button", { name: `${text("language.label")}: English` }).click();
  await page.getByRole("option", { name: "Deutsch" }).click();
  await expect(page.getByRole("alert").filter({ hasText: text("language.notLoaded") })).toBeVisible();
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();

  await page.unroute(/\/assets\/de-[\w-]+\.js$/);
  await page.getByRole("button", { name: `${text("language.label")}: English` }).click();
  await page.getByRole("option", { name: "Deutsch" }).click();
  await expect(page.getByRole("heading", { name: german["access.signIn"] as string })).toBeVisible();
  await expect(page.getByRole("alert").filter({ hasText: text("language.notLoaded") })).toHaveCount(0);
});
