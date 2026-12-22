import type { Response } from "@playwright/test";
import { expect, test, text } from "./studio";

// Rule: the page's own address is asked again at each opening (no-cache);
// its files under /assets, named by the build after their content, are kept
// a year without asking, and its scripts and styles travel compressed. Risk:
// a page kept from before an update that names files which are gone, or the
// whole page sent again, uncompressed, at every opening.
test("the page's files are kept and compressed, the page itself is asked again", async ({ page }) => {
  const files: Response[] = [];
  page.on("response", (response) => {
    if (new URL(response.url()).pathname.startsWith("/assets/")) {
      files.push(response);
    }
  });

  const opened = await page.goto("/");
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();

  expect(opened?.headers()["cache-control"]).toBe("no-cache");
  expect(files.length).toBeGreaterThan(0);
  for (const file of files) {
    const headers = await file.allHeaders();
    expect(headers["cache-control"], file.url()).toBe("max-age=31536000, immutable");
    if (/\.(js|css)$/.test(file.url())) {
      expect(headers["content-encoding"], file.url()).toMatch(/^(gzip|br)$/);
    }
  }
});
