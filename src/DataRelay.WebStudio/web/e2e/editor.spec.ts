import type { Page } from "@playwright/test";
import station from "../../../../samples/demo/linea1.json" with { type: "json" };
import { demoTypes, editor, line, openList, openStep, tallWindow, view } from "./program";
import { addTransaction, expect, signIn, signInAsNew, test, text, withStation, transactionRow, fromPersonMenu } from "./studio";

test.use({ viewport: tallWindow });

// Whole, since "Saved" is also found inside "Unsaved".
const state = (page: Page, key: "prog.state.saved" | "prog.state.unsaved") => page.getByRole("status").getByText(text(key), { exact: true });

async function openTransaction(page: Page, name: string) {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, name).click();
  await view(page, "prog.view.json").click();
  await expect(editor(page)).toBeVisible();
}

// The text is replaced whole rather than edited where it stands.
async function replaceJson(page: Page, transaction: object) {
  await editor(page).click();
  await page.keyboard.press("ControlOrMeta+a");
  await page.keyboard.insertText(JSON.stringify(transaction, null, 2));
}

async function deleteTransaction(page: Page, name: string) {
  await page.getByRole("button", { name: text("prog.delete") }).click();
  await page
    .getByRole("dialog", { name: text("prog.deleteTitle", { name }) })
    .getByRole("button", { name: text("prog.delete") })
    .click();
}

async function wayBackHeight(page: Page) {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  const box = await page.getByRole("button", { name: `‹ ${text("nav.stations")}` }).boundingBox();
  return box?.height;
}

function withProcedure(transaction: (typeof station.transactions)[number], procedure: string) {
  return JSON.parse(JSON.stringify(transaction).replace(/"procedureName":"[^"]*"/, `"procedureName":"${procedure}"`)) as object;
}

// Rule: a transaction opens as the list of its steps, the procedure the
// station file names under its EXECUTE, with nothing to save. Risk: the list
// failing to draw in one browser, which no test outside a browser can see.
test("a transaction opens as the list of its steps", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, "Workability").click();

  await expect(view(page, "prog.view.list")).toHaveAttribute("aria-pressed", "true");
  await expect(line(page, "prog.block.execute")).toContainText("dbo.Workability");
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeDisabled();
});

// Rule: the JSON view shows the station file's text for the transaction,
// the procedure the file names included, with nothing to save. Risk: the
// editor's bundle failing to load or to draw in one browser.
test("a transaction can be read as its JSON", async ({ page }) => {
  await openTransaction(page, "Workability");

  await expect(editor(page)).toContainText('"dbo.Workability"');
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeDisabled();
});

// Rule: the two views show the same unsaved program: a change typed in the
// JSON is in the list before it is saved. Risk: a list that shows the saved
// program while Save would write another.
test("a change in the JSON shows in the list", async ({ page }) => {
  await openTransaction(page, "Workability");

  await replaceJson(page, withProcedure(station.transactions[0], "dbo.Changed"));
  await view(page, "prog.view.list").click();

  await expect(line(page, "prog.block.execute")).toContainText("dbo.Changed");
});

// Rule: a change to the text marks the transaction unsaved and lets it be
// saved. Risk: a change the page does not see, so Save stays off and the
// integrator's work is lost when they leave.
test("a change to the text can be saved", async ({ page }) => {
  await openTransaction(page, "Workability");

  await replaceJson(page, withProcedure(station.transactions[0], "dbo.Changed"));

  await expect(state(page, "prog.state.unsaved")).toBeVisible();
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeEnabled();
});

// Rule: the heading says in words whether the page holds what the file holds:
// saved on opening, unsaved after a change or while the text does not read as
// JSON, saved again when the text is back to what was saved. Risk: half-typed
// text shown as saved, so the integrator trusts work that would be lost.
test("the heading says whether the program is saved", async ({ page }) => {
  await openTransaction(page, "Workability");
  await expect(state(page, "prog.state.saved")).toBeVisible();

  await replaceJson(page, withProcedure(station.transactions[0], "dbo.Changed"));
  await expect(state(page, "prog.state.unsaved")).toBeVisible();

  await replaceJson(page, station.transactions[0]);
  await expect(state(page, "prog.state.saved")).toBeVisible();

  await editor(page).click();
  await page.keyboard.press("ControlOrMeta+a");
  await page.keyboard.insertText("{");
  await expect(state(page, "prog.state.unsaved")).toBeVisible();
});

// Rule: saving writes the change to the station, so the page reloaded from
// the server shows it. Each browser saves a procedure of its own, so the
// test passes whichever browser ran before on the shared installation.
// Risk: a save the page reports while the server keeps the old program.
test("a saved change is there after a reload", async ({ page, browserName }) => {
  const procedure = `dbo.Store_${browserName}`;
  await openTransaction(page, "Store");

  await replaceJson(page, withProcedure(station.transactions[1], procedure));
  await page.getByRole("button", { name: text("prog.save") }).click();
  await expect(state(page, "prog.state.saved")).toBeVisible();

  await page.reload();
  await expect(line(page, "prog.block.execute")).toContainText(procedure);
});

const leaving = (page: Page) => page.getByRole("dialog", { name: text("leave.title") });

// Reloading asks the browser's own question, and staying answers it.
async function stayOnReload(page: Page) {
  const asked = page.waitForEvent("dialog");
  void page.reload().catch(() => undefined);
  const question = await asked;
  expect(question.type()).toBe("beforeunload");
  await question.dismiss();
}

// Rule: with changes not saved, every way out of the transaction asks first:
// a tab, the browser's back button, signing out and reloading the browser's
// tab. Staying keeps the page, its address and its changes; leaving goes
// where the person asked. With nothing to lose, a tab asks nothing. Risk: an
// integrator's work lost to a click, or a question asked about nothing.
test("leaving a transaction with changes not saved asks first", async ({ page }) => {
  await openTransaction(page, "Workability");
  await fromPersonMenu(page, "nav.account");
  await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toHaveCount(0);
  await expect(leaving(page)).toHaveCount(0);
  await page.goBack();
  await view(page, "prog.view.json").click();
  await replaceJson(page, withProcedure(station.transactions[0], "dbo.Changed"));
  const address = page.url();

  await fromPersonMenu(page, "nav.account");
  await leaving(page)
    .getByRole("button", { name: text("leave.stay") })
    .click();
  await expect(state(page, "prog.state.unsaved")).toBeVisible();

  await page.goBack();
  await expect(leaving(page)).toBeVisible();
  await leaving(page)
    .getByRole("button", { name: text("leave.stay") })
    .click();
  expect(page.url()).toBe(address);
  await expect(state(page, "prog.state.unsaved")).toBeVisible();

  // Staying on the browser's question leaves the reload unfinished for good.
  await stayOnReload(page);
  await expect(state(page, "prog.state.unsaved")).toBeVisible();

  await fromPersonMenu(page, "access.signOut");
  await leaving(page)
    .getByRole("button", { name: text("leave.stay") })
    .click();
  await page.goBack();
  await leaving(page)
    .getByRole("button", { name: text("leave.leave") })
    .click();
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
  await expect(leaving(page)).toHaveCount(0);
});

// Rule: signing out with changes not saved asks first, and leaving signs out.
// Risk: the changes lost to the sign-out button, or a sign-out the question
// swallows.
test("signing out with changes not saved asks first", async ({ page }) => {
  await openTransaction(page, "Workability");
  await replaceJson(page, withProcedure(station.transactions[0], "dbo.Changed"));

  await fromPersonMenu(page, "access.signOut");
  await leaving(page)
    .getByRole("button", { name: text("leave.leave") })
    .click();

  await expect(page.getByRole("button", { name: text("access.signIn") })).toBeVisible();
});

// Rule: deleting a transaction with changes not saved goes back to the
// station without asking about them: the deletion has already dropped them.
// Each browser deletes a transaction of its own, so the test passes
// whichever browser ran before on the shared installation. Risk: a question
// about changes that no longer exist, after the file has already changed.
test("deleting a transaction with changes not saved asks nothing more", async ({ page, browserName }) => {
  const name = `Leave_${browserName}`;
  await signIn(page);
  await addTransaction(page, "Linea1", name);
  await view(page, "prog.view.json").click();
  await replaceJson(page, { ...withProcedure(station.transactions[0], "dbo.Changed"), name });
  await expect(state(page, "prog.state.unsaved")).toBeVisible();

  await deleteTransaction(page, name);

  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
  await expect(leaving(page)).toHaveCount(0);
});

// Rule: text that does not read as a transaction is work to lose, whether it
// is not JSON or is JSON but no object: leaving by a tab or reloading the
// browser's tab asks first, and staying keeps the text. Once the text is back
// to what was saved, nothing is asked. Risk: the program behind such text
// equals the saved one, so an integrator's half-typed work would go unasked.
test("leaving with text that does not read as a transaction asks first", async ({ page }) => {
  await openTransaction(page, "Workability");
  for (const typed of ["{", "[1]"]) {
    await editor(page).click();
    await page.keyboard.press("ControlOrMeta+a");
    await page.keyboard.insertText(typed);
    await expect(state(page, "prog.state.unsaved")).toBeVisible();

    await fromPersonMenu(page, "nav.account");
    await leaving(page)
      .getByRole("button", { name: text("leave.stay") })
      .click();
    await expect(editor(page)).toContainText(typed);

    await stayOnReload(page);
    await expect(editor(page)).toContainText(typed);
  }

  await replaceJson(page, station.transactions[0]);
  await expect(state(page, "prog.state.saved")).toBeVisible();
  await fromPersonMenu(page, "nav.account");
  await expect(leaving(page)).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toHaveCount(0);
});

// Rule: findings shown on their steps are not repeated at the top of the list:
// the heading alone says there are some, with no empty list under it, while
// the JSON, which has no steps to mark, lists them under the same heading. Each
// browser breaks a station of its own, so a failure here leaves the others'
// demo station valid. Risk: a box that shows only a heading announcing a list,
// or a problem below the screen nobody is told about.
test("findings on their steps leave only the heading at the top", async ({ page, browserName }) => {
  const stationName = `Finding_${browserName}`;
  await withStation(page, stationName, "127.0.0.1:1", async () => {
    await page.goto("/");
    await addTransaction(page, stationName, "Broken");
    await view(page, "prog.view.json").click();
    await replaceJson(page, { ...withProcedure(station.transactions[0], ""), name: "Broken" });
    await page.getByRole("button", { name: text("prog.save") }).click();
    await expect(state(page, "prog.state.saved")).toBeVisible();

    const heading = page.getByText(/^Saved, with \d+ errors? to fix/);
    const box = page.locator("div").filter({ has: heading }).last();
    await expect(box.getByRole("listitem")).toHaveCount(1);

    await view(page, "prog.view.list").click();
    await expect(heading).toBeVisible();
    await expect(box.getByRole("list")).toHaveCount(0);
  });
});

// Rule: a transaction just created or renamed opens in the editor even when
// the read of the file that holds it arrives after the page has moved, never
// said to be gone meanwhile: a new one shows that the page is loading; a
// renamed one keeps its editor open on what was saved, in the view it was
// in, and takes its new name when the read arrives. Tried with that read held
// until the test lets it go, the editor's code already loaded so that the
// loading shown is the page's own. Each browser works on a station of its
// own. Risk: a transaction just made reported as no longer existing, for an
// instant or, with no way on but reloading, for good; or an editor that
// empties and opens again under the person's eyes after a rename.
test("a new or renamed transaction opens when the file's read arrives late", async ({ page, browserName }) => {
  const stationName = `Late_${browserName}`;
  await withStation(page, stationName, "127.0.0.1:1", async () => {
    await page.goto("/");
    await page.getByRole("link", { name: "Linea1", exact: true }).click();
    await transactionRow(page, "Workability").click();
    await expect(page.getByRole("heading", { name: "Workability", level: 2 })).toBeVisible();
    await page.getByRole("button", { name: text("nav.stations"), exact: true }).click();

    // A change closes the gate for the reads that follow it.
    let gate = Promise.resolve();
    let open = () => {};
    await page.route(/\/api\/stations\/[^/]+$/, async (route) => {
      if (route.request().method() === "GET") {
        await gate;
      } else {
        gate = new Promise((resolve) => {
          open = resolve;
        });
      }
      await route.continue();
    });
    const arrivesLate = async (address: RegExp, shown: () => Promise<void>) => {
      await expect(page).toHaveURL(address);
      await shown();
      await expect(page.getByText(text("tx.notFound"))).toHaveCount(0);
      open();
    };

    await addTransaction(page, stationName, "Made");
    await arrivesLate(/\/Made$/, () => expect(page.getByText(text("dashboard.loading"))).toBeVisible());
    await expect(page.getByRole("heading", { name: "Made", level: 2 })).toBeVisible();

    await view(page, "prog.view.json").click();
    await replaceJson(page, { ...station.transactions[0], name: "Renamed" });
    await page.getByRole("button", { name: text("prog.save") }).click();
    await arrivesLate(/\/Renamed$/, async () => {
      await expect(editor(page)).toContainText('"Renamed"');
      await expect(page.getByText(text("dashboard.loading"))).toHaveCount(0);
    });
    await expect(page.getByRole("heading", { name: "Renamed", level: 2 })).toBeVisible();
    await expect(view(page, "prog.view.json")).toHaveAttribute("aria-pressed", "true");
    await expect(editor(page)).toContainText('"Renamed"');
  });
});

// Rule: who may read a station but not save it, tried with an Observer, sees a
// transaction as its list of steps and is offered no JSON view at all. Each
// browser signs in with an account of its own. Risk: text that can be typed in
// and never saved, so that somebody loses work they were never able to keep.
test("who cannot save a transaction reads it only as a list", async ({ page }, testInfo) => {
  await signInAsNew(page, `Observer-${testInfo.project.name}`, "an observer's password long enough", "Observer");
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, "Workability").click();

  await expect(line(page, "prog.block.execute")).toContainText("dbo.Workability");
  await expect(page.getByRole("status").getByText(text("prog.state.readOnly"), { exact: true })).toBeVisible();
  await expect(page.getByRole("group", { name: text("prog.view") })).toHaveCount(0);
  await expect(view(page, "prog.view.json")).toHaveCount(0);
  await expect(editor(page)).toHaveCount(0);
});

// Rule: the way back from a station's page is a target of at least 32 px under
// a mouse. Risk: a line of small text that is hard to hit on a shop floor.
test("the way back is a target of a useful size", async ({ page }) => {
  expect(await wayBackHeight(page)).toBeGreaterThanOrEqual(32);
});

// With touch, since the pointer is coarse only on a touch screen.
test.describe("under a finger", () => {
  // What makes the pointer coarse, where the browser emulates it.
  test.use({ hasTouch: true });

  // Rule: under a coarse pointer the way back is a target of at least 44 px.
  // Only Chromium emulates the pointer's kind. Risk: a finger missing a target
  // sized for a mouse, which a test with a mouse cannot see.
  test("the way back is a target for a finger", async ({ page, browserName }, testInfo) => {
    testInfo.skip(browserName !== "chromium", "Only Chromium emulates a coarse pointer.");
    expect(await wayBackHeight(page)).toBeGreaterThanOrEqual(44);
  });
});

// Rule: a step opened from the list changes the unsaved program: the change
// is in the JSON at once and can be saved. Risk: a form whose changes stay
// in the form, so the JSON and Save show another program.
test("a change in a step's form shows in the JSON", async ({ page }) => {
  await openStep(page, "prog.block.execute");

  await page.getByLabel(text("prog.form.procedure")).fill("dbo.FromForm");
  await view(page, "prog.view.json").click();

  await expect(editor(page)).toContainText('"dbo.FromForm"');
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeEnabled();
});

// Rule: a change made in a form replaces text left half-typed in the JSON,
// which becomes the program's text again with nothing in error. Risk: a
// form change lost under a text that cannot be saved, or an error that
// stays after the text was put right.
test("a form's change replaces a half-typed JSON", async ({ page }) => {
  await openTransaction(page, "Workability");
  await editor(page).click();
  await page.keyboard.press("ControlOrMeta+a");
  await page.keyboard.insertText("{ half");
  await view(page, "prog.view.list").click();

  await line(page, "prog.block.execute").getByRole("button", { expanded: false }).click();
  await page.getByLabel(text("prog.form.procedure")).fill("dbo.FromForm");
  await view(page, "prog.view.json").click();

  await expect(editor(page)).toContainText('"dbo.FromForm"');
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeEnabled();
});

// Rule: a tag's PLC type is chosen among the types the server's schema
// lists for the station's controller, the last of them included, and shows
// the type the tag has. The types come from the catalog and the demo file,
// whatever its controller. Risk: a list the page failed to fetch or to read,
// leaving the integrator to guess the names.
test("a tag's PLC type is chosen from the server's list", async ({ page }) => {
  await openStep(page, "prog.block.readAll");
  const { all } = await demoTypes(page);
  const last = all.at(-1);
  const [firstTag] = station.transactions[0].steps.flatMap((step) => ("read" in step && step.read ? step.read.tags : []));
  if (!last || !firstTag) {
    throw new Error("The demo station or its controller has nothing to choose from.");
  }

  const type = page.getByRole("combobox", { name: text("prog.form.plcType") }).first();
  await expect(type).toHaveValue(firstTag.type);
  await type.selectOption(last);
  await view(page, "prog.view.json").click();

  await expect(editor(page)).toContainText(`"${last}"`);
});

// Rule: the row that adds a step stands between the last step and the answer,
// and a step added from it lands there, opens at once, and what is typed in
// its form is in the JSON.
// Risk: a new step put first, where it would run before the reads, or one
// that has to be looked for to be filled.
test("a step added above the answer lands there and opens", async ({ page }) => {
  await openList(page);
  const adding = page.getByRole("group", { name: text("prog.step.add") });
  const lastStep = await line(page, "prog.block.writeAll").boundingBox();
  const row = await adding.boundingBox();
  const answer = await line(page, "prog.block.end").boundingBox();
  expect(row!.y).toBeGreaterThan(lastStep!.y);
  expect(row!.y).toBeLessThan(answer!.y);

  await adding.getByRole("button", { name: text("prog.block.set"), exact: true }).click();

  await expect(page.getByRole("listitem")).toContainText([text("prog.block.writeAll"), text("prog.block.set"), text("prog.block.end")]);
  await expect(line(page, "prog.block.set").getByRole("button", { expanded: true })).toBeVisible();
  await page.getByLabel(text("prog.form.variable")).fill("Added");
  await view(page, "prog.view.json").click();
  await expect(editor(page)).toContainText('"Added"');
});

// Rule: at a phone's width an open step's form stays inside the page, its
// tables scrolling within it, whatever their width. Risk: the whole page
// scrolling sideways, which moves the list's own buttons off the screen.
test("an open step's form fits a phone's width", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 2000 });
  await openStep(page, "prog.block.execute");

  await expect(page.getByLabel(text("prog.form.procedure"))).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390);
});

for (const block of ["prog.block.readAll", "prog.block.writeAll"] as const) {
  // Rule: at a desktop's width of 1280 px, with the PLC panel open, the table
  // of tags of an open READ or WRITE shows all its columns without scrolling
  // sideways. Risk: dragging variables from the panel into a table whose type,
  // length or remove button lie out of sight.
  test(`the tags of ${block} fit beside the PLC panel`, async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await openStep(page, block);

    const table = page.getByRole("table", { name: text("prog.form.tags") });
    const spare = await table.evaluate((element) => element.parentElement!.clientWidth - element.scrollWidth);
    expect(spare).toBeGreaterThanOrEqual(0);
  });
}

// Rule: a step moved up changes place with the step before it, in the list
// and in the JSON, and an open form moves with its step. Risk: a list and a
// text that disagree on the order the steps run in, or the form of another
// step left open under the integrator's eyes.
test("a step moved up changes place and keeps its form open", async ({ page }) => {
  await openStep(page, "prog.block.execute");

  await line(page, "prog.block.execute")
    .getByRole("button", { name: text("prog.step.up") })
    .click();

  await expect(page.getByRole("listitem")).toContainText([text("prog.block.execute"), text("prog.block.readAll")]);
  await expect(line(page, "prog.block.execute").getByRole("button", { expanded: true })).toBeVisible();
  await expect(line(page, "prog.block.readAll").getByRole("button", { expanded: false })).toBeVisible();
  await view(page, "prog.view.json").click();
  const json = (await editor(page).textContent()) ?? "";
  expect(json.indexOf("dbo.Workability")).toBeLessThan(json.indexOf("Inputs"));
});

// Rule: a step is removed only once the integrator confirms, and then it is
// gone from the list and the JSON. Risk: a click that loses a step and all
// its tags with no question asked, or a refusal that removes it anyway.
test("a step is removed only once confirmed", async ({ page }) => {
  await openList(page);
  const remove = line(page, "prog.block.execute").getByRole("button", { name: text("prog.step.remove") });

  const asked = page.getByRole("dialog");
  await remove.click();
  await asked.getByRole("button", { name: text("stations.cancel") }).click();
  await expect(asked).toHaveCount(0);
  await expect(line(page, "prog.block.execute")).toHaveCount(1);
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeDisabled();

  await remove.click();
  await asked.getByRole("button", { name: text("prog.step.remove") }).click();
  await expect(line(page, "prog.block.execute")).toHaveCount(0);
  await view(page, "prog.view.json").click();
  await expect(editor(page)).not.toContainText("dbo.Workability");
});

// Rule: a transaction with no local variables can be given its first in
// the variables' table, with a PLC type from the server's list, and it is in
// the JSON. Risk: a table that shows only where variables already exist, so
// the first has to be typed in the JSON.
test("a local variable is added in its table", async ({ page }) => {
  await openList(page);
  const type = (await demoTypes(page)).plain.at(-1) ?? "";

  await line(page, "prog.block.variables").getByRole("button", { expanded: false }).click();
  await page.getByRole("button", { name: text("prog.form.add") }).click();
  await page.getByLabel(text("prog.form.name"), { exact: true }).fill("Count");
  await page.getByRole("combobox", { name: text("prog.form.plcType") }).selectOption(type);
  await view(page, "prog.view.json").click();

  await expect(editor(page)).toContainText('"Count"');
  await expect(editor(page)).toContainText(`"${type}"`);
});

// Addresses typed by the tests, in no controller's notation: the page keeps
// them as written.
const tagAt = (name: string) => `Workability/${name}`;

// Rule: a comparison turned into AND becomes its first part, and a second
// part added and filled is written out on the START line and in the JSON.
// Risk: a comparison typed in full rewritten from nothing to add another
// beside it, or a form whose blocks never reach the program.
test("a start's comparison grows into an AND", async ({ page }) => {
  await openList(page);
  const start = line(page, "prog.block.start");

  await start.getByRole("button", { expanded: false }).click();
  await start.getByRole("combobox", { name: text("prog.cond.kind") }).selectOption({ label: text("prog.cond.kind.all") });
  await start.getByRole("button", { name: text("prog.cond.add") }).click();
  await start
    .getByRole("combobox", { name: text("prog.cond.kind") })
    .nth(2)
    .selectOption({ label: text("prog.cond.kind.event") });
  await start.getByLabel(text("prog.form.address")).nth(1).fill(tagAt("Pronto"));

  await expect(start.getByRole("button", { expanded: true })).toContainText(
    `${station.transactions[0].start.compare?.tag.address ?? ""} = 1 ${text("prog.list.and")} ${tagAt("Pronto")} ${text("start.RisingEdge")}`,
  );
  await view(page, "prog.view.json").click();
  await expect(editor(page)).toContainText('"all"');
  await expect(editor(page)).toContainText('"RisingEdge"');
});

// Rule: a change of kind that would throw away blocks inside asks first;
// refused, nothing changes, accepted, the blocks go. Tried with an AND of
// two turned into a comparison. Risk: a condition built block by block
// lost by one wrong choice in a menu.
test("a change of kind that loses blocks asks first", async ({ page }) => {
  await openList(page);
  const start = line(page, "prog.block.start");
  await start.getByRole("button", { expanded: false }).click();
  const root = start.getByRole("combobox", { name: text("prog.cond.kind") }).first();
  await root.selectOption({ label: text("prog.cond.kind.all") });
  await start.getByRole("button", { name: text("prog.cond.add") }).click();

  const asked = page.getByRole("dialog", { name: text("prog.cond.kindTitle") });
  await root.selectOption({ label: text("prog.cond.kind.compare") });
  await asked.getByRole("button", { name: text("stations.cancel") }).click();
  await expect(start.getByRole("combobox", { name: text("prog.cond.kind") })).toHaveCount(3);

  await root.selectOption({ label: text("prog.cond.kind.compare") });
  await asked.getByRole("button", { name: text("prog.cond.kindChange") }).click();
  await expect(start.getByRole("combobox", { name: text("prog.cond.kind") })).toHaveCount(1);
});

// Rule: the start condition removed from its form leaves the file: the
// START line says there is none and the JSON has no "start". Risk: an
// empty condition saved, which the server names as broken rather than
// missing, or a removal that stays in the form.
test("a start removed leaves the program", async ({ page }) => {
  await openList(page);
  const start = line(page, "prog.block.start");

  await start.getByRole("button", { expanded: false }).click();
  await start.getByRole("button", { name: text("prog.cond.remove") }).click();

  await expect(start).toContainText(text("tx.noStart"));
  await view(page, "prog.view.json").click();
  await expect(editor(page)).not.toContainText('"start"');
});

// Rule: a reset added in the answer's form, with its tag and value, is
// counted on the END line and is in the JSON. Risk: an answer whose form
// changes nothing the PLC would receive.
test("a reset is added to the answer", async ({ page }) => {
  await openList(page);
  const [type] = (await demoTypes(page)).plain;
  const end = line(page, "prog.block.end");

  await end.getByRole("button", { expanded: false }).click();
  await end.getByRole("button", { name: text("prog.form.add") }).click();
  const row = end.getByRole("row").last();
  await row.getByLabel(text("prog.form.address")).fill(tagAt("Pronto"));
  await row.getByRole("combobox", { name: text("prog.form.plcType") }).selectOption(type);
  await row.getByLabel(text("prog.form.value")).fill("1");

  await expect(end.getByRole("button", { expanded: true })).toContainText(text("prog.list.resets", { count: 2 }));
  await view(page, "prog.view.json").click();
  // The answer is at the end of the text, past what CodeMirror draws at first.
  await editor(page).click();
  await page.keyboard.press("ControlOrMeta+End");
  await expect(editor(page)).toContainText(`"${tagAt("Pronto")}"`);
});

// Rule: reading a procedure's signature with a database that cannot be
// reached says so beside the button, as an alert, and leaves the block as it
// was, with nothing to save. The demo station's credential points at a port
// nobody listens on. Risk: a database that does not answer shown as a procedure
// with no parameters, which would empty the block.
test("a signature asked of an unreachable database leaves the block", async ({ page }) => {
  await openStep(page, "prog.block.execute");

  await page.getByRole("button", { name: text("prog.signature.read") }).click();

  await expect(line(page, "prog.block.execute").getByRole("alert")).toContainText(text("signature.unreachable", { provider: "", detail: "" }).trim());
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeDisabled();
});

// Rule: linking an execute block by name asks before it replaces a link
// the block had, leaves the block as it was when refused, and once
// accepted links the parameter to the datum of its name and counts the
// rows. Tried with the demo's first input turned to a fixed value. Risk: a
// link made by hand replaced without asking, or a confirmation that does
// not change the block.
test("linking by name asks before it replaces a link", async ({ page }) => {
  await openStep(page, "prog.block.execute");
  const execute = line(page, "prog.block.execute");
  const source = execute.getByLabel(text("prog.form.source"), { exact: true }).first();
  await execute
    .getByRole("combobox", { name: text("prog.form.sourceKind") })
    .first()
    .selectOption("value");
  await source.fill("7");

  const asked = page.getByRole("dialog", { name: text("prog.link.title") });
  await execute.getByRole("button", { name: text("prog.link.button") }).click();
  await asked.getByRole("button", { name: text("stations.cancel") }).click();
  await expect(source).toHaveValue("7");

  await execute.getByRole("button", { name: text("prog.link.button") }).click();
  await expect(asked).toContainText("OrderId");
  await asked.getByRole("button", { name: text("prog.link.button") }).click();

  await expect(source).toHaveValue("OrderId");
  await expect(execute.getByRole("status")).toContainText(text("prog.link.done", { linked: 4, toLink: 0 }));
});

// Rule: cells copied from a spreadsheet and pasted into a table land from
// the cell holding the cursor, to the right and downwards, replacing the
// rows they cover, adding those missing and leaving the others; the table
// counts the lines, and the program changes. Tried with two lines of three
// cells pasted on the second tag of the demo's read. Risk: a paste that
// the browser drops into a single field, tabs and all, in one browser.
// The cells are copied with the keyboard from a text area the test adds:
// Firefox empties the data of a paste event built by a script.
test("cells pasted from a spreadsheet fill the table", async ({ page, context, browserName }) => {
  if (browserName === "chromium") {
    await context.grantPermissions(["clipboard-read", "clipboard-write"]);
  }
  await openStep(page, "prog.block.readAll");
  const [lotType, weightType] = (await demoTypes(page)).plain;
  const read = line(page, "prog.block.readAll");
  const names = read.getByLabel(text("prog.form.as"), { exact: true });
  await page.evaluate(
    (cells) => {
      const sheet = document.createElement("textarea");
      sheet.id = "sheet";
      sheet.value = cells;
      document.body.append(sheet);
    },
    `Lot\t${tagAt("Lot")}\t${lotType}\nWeight\t${tagAt("Weight")}\t${weightType}\n`,
  );
  await page.locator("#sheet").focus();
  await page.keyboard.press("ControlOrMeta+a");
  await page.keyboard.press("ControlOrMeta+c");
  await names.nth(1).focus();
  await page.keyboard.press("ControlOrMeta+v");

  await expect(names).toHaveCount(3);
  await expect(names.nth(0)).toHaveValue("OrderId");
  await expect(names.nth(1)).toHaveValue("Lot");
  await expect(names.nth(2)).toHaveValue("Weight");
  await expect(read.getByRole("status")).toContainText(text("prog.paste.done", { count: 2 }));
  await view(page, "prog.view.json").click();
  await expect(editor(page)).toContainText('"as": "Weight"');
  await expect(page.getByRole("button", { name: text("prog.save") })).toBeEnabled();
});

// Saves the open transaction, goes back to its station and applies it with
// a reason, waiting for each step to be done.
async function saveAndApply(page: Page, reason: string) {
  await page.getByRole("button", { name: text("prog.save") }).click();
  await expect(state(page, "prog.state.saved")).toBeVisible();
  await page.getByRole("button", { name: "‹ Linea1" }).click();
  await page.getByRole("button", { name: text("apply.apply") }).click();
  const applying = page.getByRole("dialog", { name: text("apply.title", { name: "Linea1" }) });
  await applying.getByLabel(text("change.reason")).fill(reason);
  await applying.getByRole("button", { name: text("apply.apply") }).click();
  await expect(applying).toHaveCount(0);
}

// Rule: Overclock is switched on under the start at the second fastest
// interval the protocol offers, 10 ms for the demo station's, with what it
// costs in reads a second; once saved and applied, the transaction's row
// says its interval and the station's tile counts it from what runs; the
// transaction reopens with it on at 10 ms. Switched off, saved and applied
// again, every sign of it goes and the file is what runs, as the other tests
// of this shared installation expect. Risk: an Overclock the page shows but
// never writes, one the engine is never given, or a PLC polled every few
// milliseconds without its station saying so.
test("Overclock is switched on, applied, found again and switched off", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, "Workability").click();
  // The first: the warning's own items speak of the start as well.
  const start = line(page, "prog.block.start").first();
  await start.getByRole("button", { expanded: false }).click();
  const overclock = start.getByRole("switch", { name: text("field.Overclock") });
  await expect(overclock).toHaveAttribute("aria-checked", "false");

  await overclock.click();
  await expect(overclock).toHaveAttribute("aria-checked", "true");
  await expect(start.getByRole("radio", { name: text("overclock.ms", { interval: 10 }) })).toBeChecked();
  await expect(start).toContainText(text("overclock.reads", { count: 100 }));

  await saveAndApply(page, "Overclock on");
  await expect(page.locator("#transaction-Workability")).toContainText(text("tile.overclock", { interval: 10 }));
  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.stations"), exact: true })
    .click();
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toHaveAccessibleDescription(new RegExp(text("tile.overclockedShort", { count: 1 })));

  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, "Workability").click();
  await start.getByRole("button", { expanded: false }).click();
  await expect(start.getByRole("radio", { name: text("overclock.ms", { interval: 10 }) })).toBeChecked();
  await overclock.click();
  await expect(start.getByRole("radiogroup")).toHaveCount(0);

  await saveAndApply(page, "Overclock off");
  await expect(page.locator("#transaction-Workability")).not.toContainText(text("tile.overclock", { interval: 10 }));
  await expect(page.getByRole("button", { name: text("apply.apply") })).toHaveCount(0);
});
