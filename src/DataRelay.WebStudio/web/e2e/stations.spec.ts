import { addTransaction, expect, firstPieces, founder, newStation, signIn, studioHeaders, test, text, transactionRow, withStation } from "./studio";
import { damageStation } from "./installation.mjs";

// Rule: the grid shows a tile for each station of the stations folder, by
// its name, and a click on a tile opens the station's page with a row
// for each of its transactions. Risk: a station the engine runs but the
// studio does not show, or a page that never opens.
test("the grid shows the demo station and opens it", async ({ page }) => {
  await signIn(page);

  const tile = page.getByRole("link", { name: "Linea1", exact: true });
  await expect(tile).toBeVisible();
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();

  await tile.click();
  await expect(page).toHaveURL(/#\/stations\/linea1$/);
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
  await expect(transactionRow(page, "Workability")).toBeVisible();
  await expect(transactionRow(page, "Store")).toBeVisible();

  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.stations"), exact: true })
    .click();
  await expect(tile).toBeVisible();
});

// Rule: one click anywhere on a station's tile opens the station, not only on
// its name, and nothing is selected first. Risk: a tile whose larger part does
// nothing under the pointer, or a first click that is lost.
test("one click anywhere on a tile opens its station", async ({ page }) => {
  await signIn(page);
  const name = page.getByRole("link", { name: "Linea1", exact: true });
  await expect(name).toBeVisible();
  const tile = name.locator("xpath=ancestor::div[contains(concat(' ', @class, ' '), ' tile ')]");
  const box = await tile.boundingBox();
  // The empty corner at the bottom right, away from the name and from the short words that
  // keep their titles above the link.
  await tile.click({ position: { x: (box?.width ?? 0) - 40, y: (box?.height ?? 0) - 40 } });
  await expect(page).toHaveURL(/#\/stations\/linea1$/);
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
});

// Rule: a running station that has not reached its PLC offers, to whoever
// operates the stations, to try again now, and asking says nothing more when
// the station took the request: the state it shows changes by itself. Risk:
// a person left to wait out the station's backoff, or a request that fails
// without a word.
test("a station waiting for its PLC is asked to try again now", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();

  const retry = page.getByRole("button", { name: text("retry.now") });
  await expect(retry).toBeVisible();
  const asked = page.waitForResponse((response) => response.url().endsWith("/api/online/Linea1/retry"));
  await retry.click();

  expect((await asked).status()).toBe(200);
  await expect(page.getByText(text("change.refused", { count: 1 }))).toHaveCount(0);
});

// Rule: whoever may change what runs takes a running station offline and
// applies its file again from the station's page, each only with a reason;
// a database that does not answer does not stop the apply, but what could
// not be checked is shown once it is done, and a file that is what runs has
// nothing left to apply. Risk: a change to the plant made without a reason
// for the audit log, a station the page cannot put back online, or
// procedures gone online unchecked without anybody being told.
test("a station is taken offline and applied again, each with a reason", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();

  await page.getByRole("button", { name: text("offline.takeOffline") }).click();
  const offline = page.getByRole("dialog", { name: text("offline.title", { name: "Linea1" }) });
  const stop = offline.getByRole("button", { name: text("offline.takeOffline") });
  await expect(stop).toBeDisabled();
  await offline.getByLabel(text("change.reason")).fill("Line stopped for maintenance");
  await stop.click();
  await expect(offline).toHaveCount(0);
  await expect(page.getByRole("button", { name: text("offline.takeOffline") })).toHaveCount(0);

  const apply = page.getByRole("button", { name: text("apply.apply") });
  await expect(apply).toBeEnabled();
  await apply.click();
  const applying = page.getByRole("dialog", { name: text("apply.title", { name: "Linea1" }) });
  const confirm = applying.getByRole("button", { name: text("apply.apply") });
  await expect(confirm).toBeDisabled();
  await applying.getByLabel(text("change.reason")).fill("Maintenance over");
  await confirm.click();

  // The demo's database is at a port nobody listens on: the signatures go
  // unchecked, which the page says in the server's words.
  await expect(applying).toHaveCount(0);
  await expect(page.getByText(/were not checked\./).first()).toBeVisible();
  await expect(page.getByText(text("apply.applied"))).toBeVisible();
  await expect(apply).toHaveCount(0);
  await expect(page.getByRole("button", { name: text("offline.takeOffline") })).toBeVisible();
});

// Rule: a transaction is added from the station's page under a name no
// other transaction has in any case, opens in its own page with no start
// yet, and is deleted from there after a confirmation, which leaves the file
// as it was, so nothing is left to apply. Risk: a duplicate name written to
// the file, a new transaction the page cannot open, or a delete that takes
// the wrong transaction or leaves the station's file changed.
test("a transaction is added and deleted again", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await expect(page.getByRole("button", { name: text("apply.apply") })).toHaveCount(0);

  await page.getByRole("button", { name: text("tx.add") }).click();
  const adding = page.getByRole("dialog", { name: text("tx.add") });
  const create = adding.getByRole("button", { name: text("stations.create") });
  await adding.getByLabel(text("tx.name")).fill("workability");
  await expect(adding.getByText(text("tx.nameTaken"))).toBeVisible();
  await expect(create).toBeDisabled();
  await adding.getByLabel(text("tx.name")).fill("Unload");
  await create.click();

  await expect(page.getByRole("heading", { name: "Unload", level: 2 })).toBeVisible();
  await expect(page.getByText(text("tx.noStart"))).toBeVisible();

  await page.getByRole("button", { name: text("prog.delete") }).click();
  const deleting = page.getByRole("dialog", { name: text("prog.deleteTitle", { name: "Unload" }) });
  await deleting.getByRole("button", { name: text("prog.delete") }).click();

  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
  await expect(transactionRow(page, "Unload")).toHaveCount(0);
  await expect(transactionRow(page, "Workability")).toBeVisible();
  await expect(page.getByRole("button", { name: text("apply.apply") })).toHaveCount(0);
});

// Rule: a transaction added to a running station's file at once makes the
// station offer to compare the file with what runs,
// field by field with both sides, a field one side lacks shown as absent;
// a transaction's own badge of changes not applied opens only its fields,
// and a station with nothing to compare offers nothing. Risk: somebody
// applying a change they cannot see, or a transaction's comparison that
// shows another transaction's fields as its own, or a station page that
// still says its file is what runs after the file changed.
test("what differs from what runs is compared, for the station and for one transaction", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  const compare = page.getByRole("button", { name: text("compare.compare") });
  await expect(page.getByRole("button", { name: text("apply.apply") })).toHaveCount(0);
  await expect(compare).toHaveCount(0);

  await page.getByRole("button", { name: text("tx.add") }).click();
  const adding = page.getByRole("dialog", { name: text("tx.add") });
  await adding.getByLabel(text("tx.name")).fill("Unload");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(page.getByRole("heading", { name: "Unload", level: 2 })).toBeVisible();
  await page.getByRole("button", { name: "‹ Linea1" }).click();

  await compare.click();
  const station = page.getByRole("dialog", { name: text("compare.title", { name: "Linea1" }) });
  const unloadField = text("field.item.Transactions", { item: "Unload" });
  const added = station.getByRole("row").filter({ has: page.getByRole("cell", { name: unloadField, exact: true }) });
  await expect(added.getByRole("cell")).toHaveText([unloadField, text("compare.absent"), /"Unload"/]);
  await station.getByRole("button", { name: text("compare.close") }).click();
  await expect(station).toHaveCount(0);

  const unload = page.locator("#transaction-Unload");
  await expect(page.locator("#transaction-Workability").getByRole("button", { name: text("tile.differs") })).toHaveCount(0);
  await unload.getByRole("button", { name: text("tile.differs") }).click();
  const transaction = page.getByRole("dialog", { name: text("compare.title", { name: "Unload" }) });
  await expect(transaction.getByRole("cell", { name: unloadField, exact: true })).toBeVisible();
  // The cell names the field in words; its title keeps the path as written.
  for (const field of await transaction.locator("tbody tr td:first-child").evaluateAll((cells) => cells.map((cell) => cell.getAttribute("title")))) {
    expect(field).toMatch(/^Transactions\[Unload\]/);
  }
  await page.keyboard.press("Escape");
  await expect(transaction).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Unload", level: 2 })).toHaveCount(0);

  await transactionRow(page, "Unload").click();
  await page.getByRole("button", { name: text("prog.delete") }).click();
  await page
    .getByRole("dialog", { name: text("prog.deleteTitle", { name: "Unload" }) })
    .getByRole("button", { name: text("prog.delete") })
    .click();
  await expect(page.getByRole("heading", { name: "Linea1", level: 2 })).toBeVisible();
  await expect(compare).toHaveCount(0);
});

// Rule: from a station's versions, whoever may change what runs opens one,
// sees where it differs from what runs, and goes back to it with a reason;
// the station then runs from it as a new version, its page opens, and the
// saved file still holds the change that was not applied. Risk: a page that
// cannot bring back at night what ran before, or that loses somebody's work
// half done in doing it.
test("a station goes back to one of its versions", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  const { offline } = (await (await page.request.get("/api/stations/linea1", { headers: await studioHeaders(page) })).json()) as { offline: string };
  const saved = JSON.parse(offline) as { timeouts?: object };
  const save = async (station: object) => page.request.put("/api/stations/linea1", { headers: await studioHeaders(page), data: station });
  const apply = async (reason: string) => page.request.post("/api/stations/linea1/apply", { headers: await studioHeaders(page), data: { reason } });
  expect((await apply("The version to go back to")).ok()).toBe(true);
  expect((await save({ ...saved, timeouts: { ...saved.timeouts, readMs: 4321 } })).ok()).toBe(true);
  const applied = await apply("A longer wait");
  const { version } = (await applied.json()) as { version: number };

  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await page.getByRole("button", { name: text("versions.title"), exact: true }).click();
  await expect(page).toHaveURL(/#\/stations\/linea1\/:versions$/);
  const row = (number: number) => page.getByRole("row").filter({ has: page.getByRole("button", { name: text("versions.name", { number }), exact: true }) });
  await expect(row(version)).toContainText("A longer wait");
  await expect(row(version)).toContainText(text("compare.online"));

  await row(version - 1).click();
  const comparing = page.getByRole("dialog", { name: text("versions.name", { number: version - 1 }) });
  await expect(comparing.getByRole("cell", { name: "4321", exact: true })).toBeVisible();
  await comparing.getByRole("button", { name: text("versions.goBack") }).click();
  const asking = page.getByRole("dialog", { name: text("versions.goBackTitle", { name: "Linea1", number: version - 1 }) });
  await asking.getByLabel(text("change.reason")).fill("The wait was too long");
  await asking.getByRole("button", { name: text("versions.goBack") }).click();

  await expect(page).toHaveURL(/#\/stations\/linea1$/);
  await expect(page.getByRole("button", { name: text("apply.apply") })).toBeVisible();
  await page.getByRole("button", { name: text("versions.title"), exact: true }).click();
  await expect(row(version + 1)).toContainText(text("versions.from", { number: version - 1 }));
  await expect(row(version + 1)).toContainText(text("compare.online"));
  const kept = (await (await page.request.get("/api/stations/linea1", { headers: await studioHeaders(page) })).json()) as { offline: string };
  expect(JSON.parse(kept.offline)).toMatchObject({ timeouts: { readMs: 4321 } });

  // The file as the other tests find it: what runs again.
  expect((await save(saved)).ok()).toBe(true);
});

// Rule: with four eyes on, turned on by an owner on the page of the users, a
// saved change offers whoever saved it no Apply; another person approves it
// from the window that shows it, the page left open by the first offers Apply
// by itself, and the version made says who approved. Risk: a change that goes
// online on one person's word, or one approved that nobody is told of.
test("with four eyes on, a change goes online once somebody else has approved it", async ({ page, browser, browserName }) => {
  const approver = { name: `Approver-${browserName}`, password: "an approver's password long enough" };
  await signIn(page);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  await page.request.post("/api/users", { headers: await studioHeaders(page), data: { ...approver, role: "Observer", grants: ["ApproveStations"] } });
  const { offline } = (await (await page.request.get("/api/stations/linea1", { headers: await studioHeaders(page) })).json()) as { offline: string };
  const saved = JSON.parse(offline) as { timeouts?: object };
  const save = async (station: object) => page.request.put("/api/stations/linea1", { headers: await studioHeaders(page), data: station });

  await page.getByRole("button", { name: text("nav.users") }).click();
  await page.getByRole("button", { name: text("fourEyes.turnOn") }).click();
  const asking = page.getByRole("dialog", { name: text("fourEyes.turnOnTitle") });
  await asking.getByRole("button", { name: text("fourEyes.turnOn") }).click();
  const other = await browser.newContext();
  try {
    await expect(page.getByRole("button", { name: text("fourEyes.turnOff") })).toBeVisible();
    expect((await save({ ...saved, timeouts: { ...saved.timeouts, readMs: 6543 } })).ok()).toBe(true);
    await page.goto("/#/stations/linea1");
    await expect(page.getByText(text("approval.waiting", { names: founder.name }))).toBeVisible();
    await expect(page.getByRole("button", { name: text("apply.apply") })).toHaveCount(0);
    await expect(page.getByRole("button", { name: text("approval.review") })).toHaveCount(0);

    const second = await other.newPage();
    await signIn(second, approver.password, approver.name);
    await expect(second.getByText(text("tile.unapproved"))).toBeVisible();
    await second.getByRole("link", { name: "Linea1", exact: true }).click();
    await second.getByRole("button", { name: text("approval.review") }).click();
    const comparing = second.getByRole("dialog", { name: text("compare.title", { name: "Linea1" }) });
    await expect(comparing.getByRole("cell", { name: "6543", exact: true })).toBeVisible();
    await comparing.getByRole("button", { name: text("approval.approve") }).click();
    await expect(comparing).toHaveCount(0);

    const apply = page.getByRole("button", { name: text("apply.apply") });
    await expect(apply).toBeVisible();
    await apply.click();
    const applying = page.getByRole("dialog", { name: text("apply.title", { name: "Linea1" }) });
    await applying.getByLabel(text("change.reason")).fill("Seen by two");
    await applying.getByRole("button", { name: text("apply.apply") }).click();
    await expect(applying).toHaveCount(0);
    await page.getByRole("button", { name: text("versions.title"), exact: true }).click();
    await expect(page.getByRole("row").filter({ hasText: "Seen by two" }).first()).toContainText(text("versions.approvedBy", { name: approver.name }));
  } finally {
    await other.close();
    // As the other tests find it: four eyes off, and the file as it was, running.
    await page.request.post("/api/four-eyes/off", { headers: await studioHeaders(page) });
    await save(saved);
    await page.request.post("/api/stations/linea1/apply", { headers: await studioHeaders(page), data: { reason: "Browser test over" } });
  }
});

// Rule: a station saved but never applied offers the comparison too, its whole
// file against nothing running, each field absent on the running side, and
// every transaction in it carries the badge of changes not applied. Risk: a
// station that says nothing differs from what runs when nothing of it runs, so
// that applying it looks like no change.
test("a station never applied differs from what runs in its whole file", async ({ page, browserName }) => {
  const stationName = `NeverApplied_${browserName}`;
  await withStation(page, stationName, "127.0.0.1:1", async () => {
    await page.goto("/");
    await addTransaction(page, stationName, "Fresh");
    await expect(page.getByRole("heading", { name: "Fresh", level: 2 })).toBeVisible();
    await page.getByRole("button", { name: `‹ ${stationName}` }).click();

    await expect(page.locator("#transaction-Fresh").getByRole("button", { name: text("tile.differs") })).toBeVisible();
    await page.getByRole("button", { name: text("compare.compare") }).click();
    const station = page.getByRole("dialog", { name: text("compare.title", { name: stationName }) });
    const fresh = text("field.item.Transactions", { item: "Fresh" });
    const added = station.getByRole("row").filter({ has: page.getByRole("cell", { name: fresh, exact: true }) });
    await expect(added.getByRole("cell")).toHaveText([fresh, text("compare.absent"), /"Fresh"/]);
  });
});

// Rule: whoever may change the files deletes a station's file from its
// settings only with a reason, and is then back on the grid without its tile; for a
// station that runs, the dialog says that what runs keeps running. Risk: a
// file gone without a reason for the audit log, a deleted station still
// shown, or somebody deleting a running station believing it stops.
test("a station's file is deleted with a reason", async ({ page }) => {
  await signIn(page);
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await page.getByRole("button", { name: text("settings.open"), exact: true }).click();
  await page.getByRole("button", { name: text("station.delete") }).click();
  const running = page.getByRole("dialog", { name: text("station.deleteTitle", { name: "Linea1" }) });
  await expect(running.getByText(text("station.deleteRunning"))).toBeVisible();
  await running.getByRole("button", { name: text("stations.cancel") }).click();
  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.stations"), exact: true })
    .click();

  const adding = await newStation(page);
  await adding.getByLabel(text("stations.name")).fill("Scrap");
  await adding.getByLabel((await firstPieces(page)).address).fill("10.0.5.99");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(page.getByRole("heading", { name: "Scrap", level: 2 })).toBeVisible();

  await page.getByRole("button", { name: text("settings.open"), exact: true }).click();
  await page.getByRole("button", { name: text("station.delete") }).click();
  const deleting = page.getByRole("dialog", { name: text("station.deleteTitle", { name: "Scrap" }) });
  await expect(deleting.getByText(text("station.deleteConsequence"))).toBeVisible();
  const confirm = deleting.getByRole("button", { name: text("station.delete") });
  await expect(confirm).toBeDisabled();
  await deleting.getByLabel(text("change.reason")).fill("Created by mistake");
  await confirm.click();

  await expect(page).toHaveURL(/#\/stations$/);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
  await expect(page.getByRole("link", { name: "Scrap", exact: true })).toHaveCount(0);
});

// Rule: a station whose file will not open keeps its tile, under its file name,
// with its problem counted; its page says why and offers Delete, which takes a
// reason and clears it, while the other stations stay. It is named per browser,
// because both browsers share one installation. Risk: a damaged station that
// vanishes, or that nobody can get rid of without calling the API by hand.
test("a station that will not open says so and can be deleted", async ({ page, browserName }) => {
  const id = `unreadable-${browserName}`;
  await signIn(page);
  const adding = await newStation(page);
  await adding.getByLabel(text("stations.name")).fill(id);
  await adding.getByLabel((await firstPieces(page)).address).fill("10.0.5.98");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(page.getByRole("heading", { name: id, level: 2 })).toBeVisible();
  damageStation(id);

  await page.reload();
  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.stations"), exact: true })
    .click();
  const tile = page.getByRole("link", { name: id, exact: true });
  await expect(tile).toHaveAccessibleDescription(/1 error in the file/);
  await tile.click();
  await expect(page.getByText(text("stations.unreadable"))).toBeVisible();

  await page.getByRole("button", { name: text("station.delete") }).click();
  const deleting = page.getByRole("dialog", { name: text("station.deleteTitle", { name: id }) });
  await deleting.getByLabel(text("change.reason")).fill("Damaged");
  await deleting.getByRole("button", { name: text("station.delete") }).click();

  await expect(page).toHaveURL(/#\/stations$/);
  await expect(tile).toHaveCount(0);
  await expect(page.getByRole("link", { name: "Linea1", exact: true })).toBeVisible();
});
