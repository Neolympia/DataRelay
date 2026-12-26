import { expect, signIn, studioHeaders, test, text } from "./studio";

// Rule: a dialog is the browser's modal one. It opens on the field it is
// for; Tab and Shift+Tab never reach the page underneath; Escape
// closes it; and the focus then goes back to the control that opened it.
// Tried in the real browsers, since jsdom has no modal dialogs. Risk: a
// keyboard or screen reader user typing into a page they cannot see, or left
// at the top of the page each time a dialog closes.
test("a dialog keeps the focus inside and gives it back", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  const add = page.getByRole("button", { name: text("tx.add") });
  await add.click();

  const dialog = page.getByRole("dialog", { name: text("tx.add") });
  await expect(dialog.getByRole("textbox", { name: text("tx.name") })).toBeFocused();
  // Past the last control the browser may lend the focus to its own bar, as
  // Chromium does: the page has none then, and the next Tab comes back.
  const inside = () =>
    page.evaluate(() => {
      const focused = document.activeElement;
      return focused === null || focused === document.body || focused.closest("dialog") !== null;
    });
  for (const key of ["Tab", "Tab", "Tab", "Tab", "Shift+Tab", "Shift+Tab", "Shift+Tab", "Shift+Tab", "Shift+Tab"]) {
    await page.keyboard.press(key);
    expect(await inside(), `after ${key}`).toBe(true);
  }

  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(add).toBeFocused();
});

// Rule: on a phone, a window opened over another keeps the margin every window
// has from the screen's edges, as the one beneath it does. Tried with the
// question that confirms deleting an account, asked over that account's own
// window, which scrolls on a phone. Risk: a question pressed against the edge
// of the screen, its border and its first letters out of sight.
test("a window over another keeps its margins on a phone", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  // Both browsers share one installation: the name is the browser's own, and made once.
  const name = `Margins-${test.info().project.name}`;
  await page.request.post("/api/users", {
    headers: await studioHeaders(page),
    data: { name, password: "an observer's password long enough", role: "Observer" },
  });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto("/#/users");
  await page.getByRole("main").getByRole("button", { name: name, exact: true }).click();
  const account = page.getByRole("dialog", { name: name, exact: true });
  await account.getByRole("button", { name: text("users.delete"), exact: true }).click();
  const asked = page.getByRole("dialog", { name: text("users.deleteTitle", { name }) });
  await expect(asked).toBeVisible();

  for (const panel of [account.locator(":scope > div > *"), asked.locator(":scope > div > *")]) {
    const box = await panel.boundingBox();
    expect(box?.x, "left margin").toBeGreaterThanOrEqual(16);
    expect((box?.x ?? 0) + (box?.width ?? 0), "right margin").toBeLessThanOrEqual(390 - 16);
  }
});

// Rule: a window taller than the screen allows scrolls only between its title and its
// answers, which stay in sight, and draws a line at an edge with more beyond it, gone once
// that end is reached. Tried with a new user on a short screen, in the real browsers, since
// jsdom lays nothing out. Risk: a role or a permission nobody knows is there, or a window
// whose Create has to be looked for.
test("a window that scrolls keeps its answers in sight and says where there is more", async ({ page }) => {
  await signIn(page);
  await page.setViewportSize({ width: 1280, height: 600 });
  await page.getByRole("button", { name: text("nav.users") }).click();
  await page.getByRole("button", { name: text("users.newPerson") }).click();
  const window = page.getByRole("dialog", { name: text("users.newPerson") });
  const create = window.getByRole("button", { name: text("users.create") });
  const name = window.getByRole("textbox", { name: text("users.name"), exact: true });
  await expect(create).toBeInViewport();

  // The box that scrolls, told by scrolling, and whether each of its edges is drawn.
  const scrolling = await name.evaluateHandle((field) => {
    let box = field.parentElement!;
    while (getComputedStyle(box).overflowY !== "auto") {
      box = box.parentElement!;
    }
    return box;
  });
  const drawn = () =>
    scrolling.evaluate((box) => {
      const { borderTopColor, borderBottomColor } = getComputedStyle(box);
      return { above: borderTopColor !== "rgba(0, 0, 0, 0)", below: borderBottomColor !== "rgba(0, 0, 0, 0)" };
    });
  await expect.poll(drawn).toEqual({ above: false, below: true });
  await scrolling.evaluate((box) => box.scrollTo(0, 40));
  await expect.poll(drawn).toEqual({ above: true, below: true });
  await scrolling.evaluate((box) => box.scrollTo(0, box.scrollHeight));
  await expect.poll(drawn).toEqual({ above: true, below: false });
  await expect(create).toBeInViewport();
});
