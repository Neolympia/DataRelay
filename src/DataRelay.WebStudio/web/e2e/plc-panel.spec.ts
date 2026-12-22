import type { Locator } from "@playwright/test";
import en from "../src/i18n/en";
import { demoTypes, openStep, openWorkability, panel } from "./program";
import { expect, test, text, withStation } from "./studio";

// Rule: the panel beside the transaction editor lists every saved station's
// PLC with whether DataRelay reaches it; one it does not reach is shown so
// and does not open, and with no READ or WRITE open the "+" says where it
// would append. Tried with a station whose PLC is on a port nobody listens
// on. Risk: a panel that offers to browse a PLC it cannot reach, or a list
// that never draws in one browser.
test("a PLC that cannot be reached is listed and does not open", async ({ page, browserName }) => {
  const name = `Unreachable_${browserName}`;
  await withStation(page, name, "127.0.0.1:1", async () => {
    await page.goto("/");
    await openWorkability(page);

    const plc = panel(page).getByRole("button", { name: new RegExp(`^${name}`) });
    await expect(plc).toContainText(text("plc.state.Unreachable"));
    await expect(plc).toBeDisabled();
    await expect(panel(page)).toContainText(text("plc.noTarget"));
  });
});

// Variables as the panel hands them over when dragged, dropped by the test
// itself one after the other in the same instant: each has a type, so taking
// it asks the PLC nothing. Of the demo controller's first type without a
// length unless the node says otherwise; at an address in no controller's
// notation, since the page takes it as the panel gives it.
async function dropVariables(target: Locator, members: string[], shape: Record<string, unknown> = {}) {
  const [plain] = (await demoTypes(target.page())).plain;
  await target.evaluate(
    (element, { members, shape, plain }) => {
      for (const member of members) {
        const data = new DataTransfer();
        const item = {
          station: "linea1",
          node: {
            name: member,
            address: `Types/${member}`,
            kind: "Value",
            typeName: plain,
            type: plain,
            maxLength: null,
            elements: null,
            expandable: false,
            ...shape,
          },
          name: `Types.${member}`,
        };
        data.setData("application/x-datarelay-plc-node", JSON.stringify(item));
        for (const type of ["dragover", "drop"]) {
          element.dispatchEvent(new DragEvent(type, { dataTransfer: data, bubbles: true, cancelable: true }));
        }
      }
    },
    { members, shape, plain },
  );
}

const dropVariable = (target: Locator, member: string, shape: Record<string, unknown> = {}) => dropVariables(target, [member], shape);

// Rule: a variable dropped on a tag's node field fills that tag alone, and
// one dropped elsewhere on a table of tags becomes a row at its end, named
// as the panel names it. Tried with one variable on the first node of the
// READ ALL and another on the table's caption. Risk: a drop that one browser
// ignores, or that fills the field and appends a row too.
test("a dropped variable fills a tag field or appends to the table", async ({ page }) => {
  await openStep(page, "prog.block.readAll");
  const nodes = page.getByRole("textbox", { name: text("prog.form.address") });
  const before = await nodes.count();

  await dropVariable(nodes.first(), "Flag");
  await expect(nodes.first()).toHaveValue("Types/Flag");
  await expect(nodes).toHaveCount(before);

  await dropVariable(page.getByRole("table", { name: text("prog.form.tags") }).locator("caption"), "Ready");
  await expect(nodes).toHaveCount(before + 1);
  await expect(page.getByRole("textbox", { name: text("prog.form.as") }).last()).toHaveValue("Types.Ready");
  await expect(panel(page).getByRole("status")).toHaveText(en["plc.added"].one.replace("{count}", "1"));
});

// Rule: variables whose leaves arrive together, before the page has drawn
// the first, each go into the block, in the order they were given, none
// undoing another. Tried with two variables dropped on the READ ALL's table in
// the same instant. Risk: the second insertion starting from the program as
// it was before the first, so the first row vanishes without a word.
test("variables that arrive together are all inserted", async ({ page }) => {
  await openStep(page, "prog.block.readAll");
  const names = page.getByRole("textbox", { name: text("prog.form.as") });
  const before = await names.count();

  await dropVariables(page.getByRole("table", { name: text("prog.form.tags") }).locator("caption"), ["First", "Second"]);

  await expect(names).toHaveCount(before + 2);
  await expect(names.nth(before)).toHaveValue("Types.First");
  await expect(names.nth(before + 1)).toHaveValue("Types.Second");
});

// Rule: an array dropped on a table of tags is one row of its elements, read
// from the first unless a start is typed, and an array of texts keeps the
// length of each, all three in the row's fields. Tried with an array of 10
// texts 8 long, of the first type that takes a length, and a start of 3.
// Risk: an array row whose elements, start or length the person cannot see
// or change.
test("a dropped array is one row of its elements and start", async ({ page }) => {
  await openStep(page, "prog.block.readAll");

  const [sized] = (await demoTypes(page)).sized;
  await dropVariable(page.getByRole("table", { name: text("prog.form.tags") }).locator("caption"), "Lines", {
    kind: "Array",
    typeName: sized,
    type: sized,
    maxLength: 8,
    elements: 10,
    expandable: true,
  });

  await expect(page.getByRole("textbox", { name: text("prog.form.as") }).last()).toHaveValue("Types.Lines");
  await expect(page.getByRole("spinbutton", { name: text("prog.form.elements") }).last()).toHaveValue("10");
  await expect(page.getByRole("spinbutton", { name: text("prog.form.maxLength") }).last()).toHaveValue("8");
  const start = page.getByRole("spinbutton", { name: text("prog.form.start") }).last();
  await expect(start).toHaveValue("");
  await start.fill("3");
  await expect(start).toHaveValue("3");
});
