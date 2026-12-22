import italian from "../src/i18n/it";
import { expect, signIn, test, text, personMenu, fromPersonMenu } from "./studio";

// Rule: the right name and password open the stations, and signing out
// brings back the sign-in form, which then stays on a reload. Risk: a
// session that outlives its sign-out in the browser, so whoever sits at the
// machine next keeps the founder's rights.
test("signing in opens the stations and signing out closes them", async ({ page }) => {
  await signIn(page);
  await expect(personMenu(page)).toBeVisible();

  await fromPersonMenu(page, "access.signOut");
  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
  await page.reload();
  await expect(page.getByRole("heading", { name: text("access.signIn") })).toBeVisible();
  await expect(personMenu(page)).toHaveCount(0);
});

// Rule: a wrong password is refused with the message for a wrong name or
// password and the form stays, signed out. One attempt per browser keeps
// the installation under the three wrong attempts that shut an address.
// Risk: a refusal the page does not show, or one it takes for a success.
test("a wrong password is refused and nobody is signed in", async ({ page }) => {
  await signIn(page, "not the founder's password at all");

  await expect(page.getByText(text("access.wrongCredentials"))).toBeVisible();
  await expect(personMenu(page)).toHaveCount(0);
});

// Rule: a field of the screens before sign-in is named inside itself, and
// its name stands clear above the text whenever the field has the focus or
// holds a value, the focus on it or elsewhere; only an empty field left
// alone keeps its name where the text goes. Risk: the name drawn over what
// was typed, as when the resting place outweighed the risen one and won as
// soon as the focus left a filled field.
test("a field's name stays clear of what is typed in it", async ({ page }) => {
  await page.goto("/");
  const field = page.getByLabel(text("access.name"));
  const name = page.getByText(text("access.name"), { exact: true });
  const clear = async () => {
    const [named, box, padding] = await Promise.all([
      name.boundingBox(),
      field.boundingBox(),
      field.evaluate((input) => parseFloat(getComputedStyle(input).paddingTop)),
    ]);
    // The name's middle above the top of the text's line: its line box may touch the text's, its letters not.
    return named !== null && box !== null && named.y + named.height / 2 < box.y + padding;
  };

  await field.focus();
  await expect.poll(clear).toBe(true);

  await field.fill("founder");
  await page.getByRole("heading", { name: text("access.signIn") }).click();
  await expect(field).not.toBeFocused();
  await expect.poll(clear).toBe(true);

  await field.fill("");
  await page.getByRole("heading", { name: text("access.signIn") }).click();
  await expect.poll(clear).toBe(false);
});

// Rule: a language chosen in the top bar that the account could not keep is
// said on the page, in the language chosen, which the page keeps showing.
// Risk: a person who believes the next sign-in opens in their language while
// the account kept the old one.
test("a language the account could not keep is said", async ({ page }) => {
  await signIn(page);
  await expect(personMenu(page)).toBeVisible();
  await page.route("/api/access/language", (route) => route.fulfill({ status: 500, body: "" }));
  await page.getByRole("button", { name: `${text("language.label")}: English` }).click();
  await page.getByRole("option", { name: "Italiano" }).click();
  await expect(page.getByText(italian["language.notSaved"] as string)).toBeVisible();
});
