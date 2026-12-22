import type { Page } from "@playwright/test";
import station from "../../../../samples/demo/linea1.json" with { type: "json" };
import { readCatalog, signIn, text, transactionRow } from "./studio";

// The transaction editor as the browser tests open it, on the demo station.

// CodeMirror draws only the lines near the screen: a tall window keeps a
// whole transaction drawn, so its text can be looked for anywhere in it.
export const tallWindow = { width: 1280, height: 2000 };

export const editor = (page: Page) => page.locator(".cm-content");

export const view = (page: Page, key: "prog.view.list" | "prog.view.json") => page.getByRole("button", { name: text(key), exact: true });

export const line = (
  page: Page,
  block:
    "prog.block.execute" | "prog.block.readAll" | "prog.block.writeAll" | "prog.block.set" | "prog.block.variables" | "prog.block.start" | "prog.block.end",
) => page.getByRole("listitem").filter({ hasText: text(block) });

// The demo station's transaction, opened from the stations' page.
export async function openWorkability(page: Page) {
  await page.getByRole("link", { name: "Linea1", exact: true }).click();
  await transactionRow(page, "Workability").click();
}

export async function openList(page: Page) {
  await signIn(page);
  await openWorkability(page);
}

type Opened = "prog.block.execute" | "prog.block.readAll" | "prog.block.writeAll";

// Opens a block of the transaction open in the editor.
export async function openBlock(page: Page, block: Opened) {
  await line(page, block).getByRole("button", { expanded: false }).click();
}

export async function openStep(page: Page, block: Opened) {
  await openList(page);
  await openBlock(page, block);
}

// The PLC types of the demo station's controller, in the server catalog's
// order, the order the editor's lists offer them: a test picks among these
// instead of naming one controller's types. `plain` takes no length, `sized`
// does.
export async function demoTypes(page: Page) {
  const controller = (await readCatalog(page)).controllers.find((each) => each.name === station.controller);
  if (!controller) {
    throw new Error("The catalog lacks the demo station's controller.");
  }
  const names = (types: typeof controller.types) => types.map((type) => type.name);
  return {
    all: names(controller.types),
    plain: names(controller.types.filter((type) => !type.takesLength)),
    sized: names(controller.types.filter((type) => type.takesLength)),
  };
}

export const panel = (page: Page) => page.getByRole("complementary", { name: text("plc.panel") });
