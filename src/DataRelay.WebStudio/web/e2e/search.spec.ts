import type { Page } from "@playwright/test";
import type { FoundDevice, Search } from "../src/search/search";
import { expect, firstPieces, fromPersonMenu, pieceShown, readCatalog, signIn, studioHeaders, test, text } from "./studio";

async function open(page: Page) {
  await page.getByRole("button", { name: text("stations.add") }).click();
  return page.getByRole("dialog", { name: text("stations.new") });
}

// The window's search answered with what the test says, so every state shows
// whatever devices the computer's networks hold.
async function answerSearch(page: Page, search: () => Search) {
  await page.route("/api/search", (route) => route.fulfill({ json: route.request().method() === "GET" ? { search: search() } : { began: false } }));
}

const searchOf = (parts: Partial<Search>): Search => ({
  state: "Finished",
  started: "2026-01-01T00:00:00Z",
  sources: [],
  trying: null,
  devices: [],
  leftOut: false,
  ...parts,
});

function deviceOf(controller: string, parts: Partial<FoundDevice>): FoundDevice {
  const nothing = {
    model: null,
    orderNumber: null,
    firmware: null,
    name: null,
    address: null,
    otherAddresses: [],
    mac: null,
    neighbourOf: null,
    neighbourPort: null,
    station: null,
  };
  return { controller, ...nothing, probes: [], answers: [], state: "Ready", ...parts };
}

// Rule: opened with no search to show, the window begins one by itself on the
// computer's networks; the square stops it for everybody, and the same button
// then begins it again; entering by hand is offered throughout and creates
// the station. Tried on the real search. Risk: a window that never searches,
// a search nobody can stop, or no way to a station where no PLC is found.
test("the window searches by itself, stops and starts again, and a station is entered by hand", async ({ page, browserName }) => {
  const name = `ByHand_${browserName}`;
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  // The browser that ran before may have left results that are still kept:
  // those are shown, and the search is begun from the window.
  const kept = ((await (await page.request.get("/api/search", { headers: await studioHeaders(page) })).json()) as { search: Search | null }).search;
  const adding = await open(page);
  if (kept !== null && kept.state !== "Running") {
    await adding.getByRole("button", { name: text("search.again") }).click();
  }
  await expect(adding.getByRole("button", { name: text("search.stop") })).toBeVisible();
  await adding.getByRole("button", { name: text("search.stop") }).click();
  await expect(adding.getByText(text("search.state.stopped"))).toBeVisible();
  await adding.getByRole("button", { name: text("search.again") }).click();
  await expect(adding.getByRole("button", { name: text("search.stop") })).toBeVisible();
  await adding.getByRole("button", { name: text("search.stop") }).click();
  await expect(adding.getByText(text("search.state.stopped"))).toBeVisible();

  await adding.getByRole("button", { name: text("search.manual") }).click();
  await adding.getByLabel(text("stations.name")).fill(name);
  await adding.getByLabel((await firstPieces(page)).address).fill("10.0.5.97");
  await adding.getByRole("button", { name: text("stations.create") }).click();
  await expect(page.getByRole("heading", { name, level: 2 })).toBeVisible();
  await page.request.post(`/api/stations/${encodeURIComponent(name.toLowerCase())}/delete`, {
    headers: await studioHeaders(page),
    data: { reason: "Browser test" },
  });
});

// Rule: a device a station can be made for is a button that fills in the
// second step, with the name it goes by, its controller and the address and
// port where the protocol answered, all still to be changed, and the
// protocol on the cable offers the choices its server offered there, the
// strongest set, and closes once one is clicked or picked with Space or
// Enter, while arrows keep it open; any other is shown with its reason and
// cannot be chosen. Risk: a station made for a PLC that cannot be used, one
// typed again by hand, or a PLC missing with no reason.
test("a found device fills in the second step, and one that cannot be used says why", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  const { known, controller, address } = await firstPieces(page);
  const protocol = known.protocols.find((each) => each.controllers.includes(controller.name))!;
  const label = pieceShown(protocol.label);
  await answerSearch(page, () =>
    searchOf({
      devices: [
        deviceOf(controller.name, {
          model: "CPU One",
          name: "plc-line-3",
          address: "10.0.5.12",
          mac: "02:00:00:00:00:01",
          // The server there offers every choice of the protocol's fields but the first.
          answers: [
            {
              protocol: protocol.name,
              address: "10.0.5.12",
              port: 4841,
              offered: Object.fromEntries(protocol.fields.map((field) => [field.key, field.choices.slice(1)])),
            },
          ],
        }),
        deviceOf(controller.name, { model: "CPU Two", mac: "02:00:00:00:00:02", state: "Used", station: "Oven 2" }),
        deviceOf(controller.name, { model: "CPU Three", mac: "02:00:00:00:00:03", state: "ProtocolOff" }),
        deviceOf(controller.name, { model: "CPU Four", mac: "02:00:00:00:00:04", state: "NoAddress", neighbourOf: "plc-line-3", neighbourPort: "P2" }),
        deviceOf(controller.name, { model: "CPU Five", mac: "02:00:00:00:00:05", state: "OutsideNetworks" }),
        deviceOf(controller.name, { model: "CPU Six", mac: "02:00:00:00:00:06", state: "Untried" }),
      ],
    }),
  );
  const adding = await open(page);
  for (const reason of [
    text("search.device.used", { station: "Oven 2" }),
    text("search.device.off", { protocol: label }),
    text("search.device.noAddress"),
    text("search.device.neighbourAt", { device: "plc-line-3", port: "P2" }),
    text("search.device.outside"),
    text("search.device.untried"),
  ]) {
    await expect(adding.getByText(reason, { exact: true })).toBeVisible();
  }
  await expect(adding.getByRole("button", { name: /CPU / })).toHaveCount(1);

  await adding.getByRole("button", { name: /CPU One/ }).click();
  await expect(adding.getByLabel(text("stations.name"))).toHaveValue("plc-line-3");
  await expect(adding.getByRole("radiogroup", { name: text("stations.controller") }).getByRole("radio", { name: pieceShown(controller.label) })).toBeChecked();
  await expect(adding.getByLabel(address)).toHaveValue("10.0.5.12:4841");
  await adding.getByRole("button", { name: new RegExp(label) }).click();
  for (const field of protocol.fields.filter((each) => each.choices.length > 0)) {
    const choices = adding.getByRole("radiogroup", { name: pieceShown(field.label) });
    await expect(choices.getByRole("radio")).toHaveCount(field.choices.length - 1);
    await expect(choices.getByRole("radio", { name: new RegExp(field.choices[1]) })).toBeChecked();
  }
  await expect(adding.getByText(text("link.offered"))).toBeVisible();
  // Arrows move the choice and keep the list open; Escape closes it alone.
  await adding.getByRole("radio", { checked: true }).first().focus();
  await page.keyboard.press("ArrowDown");
  await expect(adding.getByText(text("link.offered"))).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(adding).toBeVisible();
  await expect(adding.getByText(text("link.offered"))).toHaveCount(0);
  // A choice clicked is set, and closes the list.
  await adding.getByRole("button", { name: new RegExp(label) }).click();
  const chosen = protocol.fields.find((each) => each.choices.length > 0)!;
  const last = chosen.choices.at(-1)!;
  await adding
    .getByRole("radiogroup", { name: pieceShown(chosen.label) })
    .getByText(last)
    .click();
  await expect(adding.getByText(text("link.offered"))).toHaveCount(0);
  await expect(adding.getByRole("button", { name: new RegExp(last) })).toBeVisible();
  // From the keyboard, Space picks the choice the arrows reached and closes
  // the list, and Enter closes it on the one set.
  const strongest = chosen.choices[1];
  await adding.getByRole("button", { name: new RegExp(label) }).click();
  await adding.getByRole("radio", { checked: true }).first().focus();
  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("Space");
  await expect(adding.getByText(text("link.offered"))).toHaveCount(0);
  await expect(adding.getByRole("button", { name: new RegExp(strongest) })).toBeFocused();
  await adding.getByRole("button", { name: new RegExp(label) }).click();
  await adding.getByRole("radio", { checked: true }).first().focus();
  await page.keyboard.press("Enter");
  await expect(adding.getByText(text("link.offered"))).toHaveCount(0);
  await expect(adding.getByRole("button", { name: new RegExp(strongest) })).toBeVisible();
  await adding.getByLabel(text("stations.name")).fill("Line3");
  await expect(adding.getByLabel(text("stations.name"))).toHaveValue("Line3");
});

// Rule: a probe that cannot listen on the cables is a row with a few words
// for why, and the whole reason is shown on asking; the sources, closed under
// the devices, open by themselves when such a row appears. Risk: PLCs not
// found with nobody told that a way of finding them is off.
test("a source that is not active says why", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  const probe = (await readCatalog(page)).probes[0];
  const obstacle = { code: "The whole reason.", label: "missing part", message: "The whole reason." };
  await answerSearch(page, () => searchOf({ sources: [{ kind: "Link", name: probe.name, interface: null, done: 0, total: 0, found: 0, obstacle }] }));
  const adding = await open(page);
  await expect(adding.getByRole("button", { name: text("search.sources.title") })).toHaveAttribute("aria-expanded", "true");
  await expect(adding.getByText(text("search.source.off", { reason: "missing part" }))).toBeVisible();
  await expect(adding.getByText("The whole reason.")).toHaveCount(0);
  await adding.getByRole("button", { name: text("search.source.why") }).click();
  await expect(adding.getByText("The whole reason.")).toBeVisible();
});

// Rule: a range added while a search runs waits for the next one, and the
// window begins that one by itself with the range when the first comes to its
// end; a range taken away is asked no more; a range the server refuses is
// said and not kept. Risk: a range nobody searches, or one searched
// again after it was taken away.
test("a range added while a search runs is searched when it ends", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  let state: Search["state"] = "Running";
  const asked: string[] = [];
  await page.route("/api/search", async (route) => {
    if (route.request().method() === "GET") {
      await route.fulfill({ json: { search: searchOf({ state }) } });
      return;
    }
    const { ranges } = route.request().postDataJSON() as { ranges: { first: string; last: string }[] };
    if (ranges.some((range) => range.first === "wrong")) {
      await route.fulfill({
        status: 400,
        json: { code: "search.rangeNotAddresses", message: "Refused.", values: { first: "wrong", last: "10.0.7.9", max: 1024 } },
      });
      return;
    }
    asked.push(ranges.map((range) => `${range.first}-${range.last}`).join());
    await route.fulfill({ json: { began: state !== "Running" } });
  });
  const adding = await open(page);
  const add = async (first: string) => {
    await adding.getByLabel(text("search.rangeFirst")).fill(first);
    await adding.getByLabel(text("search.rangeLast")).fill("10.0.7.9");
    await adding.getByRole("button", { name: text("search.rangeAdd"), exact: true }).click();
  };
  await adding.getByRole("button", { name: text("search.sources.title") }).click();
  await adding.getByRole("button", { name: text("search.addRange") }).click();
  await add("wrong");
  await expect(adding.getByText(text("search.rangeNotAddresses", { first: "wrong", last: "10.0.7.9" }))).toBeVisible();
  await expect(adding.getByText(text("search.source.waiting"))).toHaveCount(0);
  await add("10.0.7.1");
  await expect(adding.getByText(text("search.source.waiting"))).toBeVisible();
  expect(asked).toEqual(["10.0.7.1-10.0.7.9"]);

  state = "Finished";
  await expect.poll(() => asked).toEqual(["10.0.7.1-10.0.7.9", "10.0.7.1-10.0.7.9"]);
  await adding.getByRole("button", { name: text("search.removeRange") }).click();
  await adding.getByRole("button", { name: text("search.again") }).click();
  await expect.poll(() => asked.at(-1)).toBe("");
});

// Rule: while a search runs, the name and the line under it keep their
// heights and the window its size, however long what they show; characters
// run even on a computer that asks for reduced motion, and only the account's
// choice of a still page stops them, showing a found device's name whole.
// Risk: a window that jumps under the pointer, the page still by a computer's
// setting nobody chose for it, or movement shown to whoever asked for none.
test("the search's head keeps its height, and stays still only by the account's choice", async ({ page }) => {
  await signIn(page);
  await expect(page.getByRole("button", { name: text("stations.add") })).toBeVisible();
  const { controller } = await firstPieces(page);
  const devices: FoundDevice[] = [];
  let turn = 0;
  await answerSearch(page, () => {
    turn++;
    devices.push(
      deviceOf(controller.name, {
        model: "A very long model name ".repeat(turn * 3),
        mac: `02:00:00:00:01:${String(turn).padStart(2, "0")}`,
        state: "NoAddress",
      }),
    );
    return searchOf({ state: "Running", trying: { address: `10.0.5.${turn}`, piece: "unknown ".repeat(turn * 20) }, devices: [...devices] });
  });
  const adding = await open(page);
  // Measured from the moment the search works: a new one remounts its name.
  await expect(adding.getByRole("button", { name: text("search.stop") })).toBeVisible();
  const name = adding.locator("[data-search-name]");
  const line = adding.locator("[data-search-line]");
  const heights = new Set<string>();
  for (let at = 0; at < 20; at++) {
    const boxes = await Promise.all([name, line, adding].map((each) => each.boundingBox()));
    heights.add(boxes.map((box) => Math.round(box?.height ?? 0)).join());
    await page.waitForTimeout(200);
  }
  expect([...heights]).toHaveLength(1);

  await page.emulateMedia({ reducedMotion: "reduce" });
  const noise = name.locator(".text-cyan");
  await expect.poll(async () => (await noise.textContent()) ?? "", { intervals: [50] }).not.toBe("");

  await page.keyboard.press("Escape");
  await fromPersonMenu(page, "nav.account");
  const motion = page.getByRole("switch", { name: text("motion.switch") });
  // The switch turns before its choice is kept with the account: opening the page again
  // sooner would cut the request short and bring the old choice back.
  const kept = page.waitForResponse((response) => response.url().endsWith("/api/access/motion") && response.ok());
  await motion.click();
  await kept;
  await expect(motion).toHaveAttribute("aria-checked", "false");
  try {
    // Opened again from the start: the choice comes back from the account.
    await page.goto("/");
    const again = await open(page);
    const whole = () => devices.at(-1)!.model!.trim();
    await expect.poll(async () => (await again.locator("[data-search-name]").textContent())?.trim() === whole()).toBe(true);
  } finally {
    await page.keyboard.press("Escape");
    await fromPersonMenu(page, "nav.account");
    await page.getByRole("switch", { name: text("motion.switch") }).click();
    await expect(page.getByRole("switch", { name: text("motion.switch") })).toHaveAttribute("aria-checked", "true");
  }
});
