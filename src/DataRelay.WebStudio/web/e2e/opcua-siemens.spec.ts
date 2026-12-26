import type { PlcCertificate } from "../src/certificates";
import { benchEndpoint, plcThumbprint } from "./installation.mjs";
import { openBlock, openWorkability, panel } from "./program";
import { expect, studioHeaders, test, text, withStation } from "./studio";

// The PLC panel against the bench: an S7-1500 reached over OPC UA, so its
// station is a Siemens one whatever controller the catalog lists first.

// Rule: on a real S7-1500, a PLC whose certificate the studio does not trust
// is refused when it opens, and once trusted shows its data blocks; a "+" on
// a structure appends each of its members to the READ opened last, named
// from the data block down, and dragging an array onto the block's table
// appends it as one array tag; a STRING at the top of a data block has no length
// until its String[?] asks the PLC, and then the block's row of it takes the
// length found. Tried with the bench's DB Types: Recipe (Speed, Label), Ints
// (three Int) and AString (String[30], 9 refused writes). Skipped without
// DATARELAY_TEST_OPCUA_ENDPOINT.
// Risk: a panel whose tree, names, insertion or lengths work against a
// stand-in but not against the PLC it is for.
test("a trusted PLC's variables go into the open READ", async ({ page, browserName }, testInfo) => {
  testInfo.skip(benchEndpoint === null, "No PLC to test against: DATARELAY_TEST_OPCUA_ENDPOINT is not set.");
  const name = `Bench_${browserName}`;
  await withStation(
    page,
    name,
    benchEndpoint ?? "",
    async () => {
      await page.goto("/");
      await openWorkability(page);
      const plc = panel(page).getByRole("button", { name: new RegExp(`^${name}`) });
      await expect(plc).toContainText(text("plc.state.Reachable"));

      await plc.click();
      await expect(panel(page)).toContainText(text("browse.unreachable", { detail: "" }).trim());
      const certificates = (await (await page.request.get("/api/certificates", { headers: await studioHeaders(page) })).json()) as PlcCertificate[];
      const refused = certificates.find((each) => each.standing === "Rejected" && each.thumbprint !== plcThumbprint);
      if (!refused) {
        throw new Error("The bench's certificate was not refused.");
      }
      // The bench's certificate leaves as it came, so the other browser is
      // refused it first too, and the certificates page finds none of it.
      const bench = `/api/certificates/${refused.thumbprint}`;
      try {
        const trusted = await page.request.post(`${bench}/trust`, { headers: await studioHeaders(page), data: { reason: "Bench" } });
        expect(trusted.ok()).toBe(true);
        await plc.click();
        await plc.click();
        await panel(page).getByRole("button", { name: "Types", exact: true }).click();

        await openBlock(page, "prog.block.readAll");
        const names = page.getByRole("textbox", { name: text("prog.form.as") });
        const before = await names.count();
        await panel(page)
          .getByRole("button", { name: text("plc.add", { name: "Types.Recipe" }) })
          .click();
        await expect(panel(page).getByRole("status")).toHaveText(text("plc.added", { count: 2 }));
        await panel(page)
          .getByText("Ints", { exact: true })
          .dragTo(page.getByRole("table", { name: text("prog.form.tags") }).locator("caption"));

        const added = ["Types.Recipe.Speed", "Types.Recipe.Label", "Types.Ints"];
        await expect(names).toHaveCount(before + added.length);
        for (const [at, each] of added.entries()) {
          await expect(names.nth(before + at)).toHaveValue(each);
        }
        await expect(page.getByRole("spinbutton", { name: text("prog.form.elements") }).last()).toHaveValue("3");

        await panel(page)
          .getByRole("button", { name: text("plc.add", { name: "Types.AString" }) })
          .click();
        const lengths = page.getByRole("spinbutton", { name: text("prog.form.maxLength") });
        await expect(names.last()).toHaveValue("Types.AString");
        await expect(lengths.last()).toHaveValue("");
        await panel(page)
          .getByRole("button", { name: text("plc.length.find", { name: "Types.AString" }) })
          .click();
        await expect(panel(page).getByRole("status")).toContainText(text("plc.length.found", { name: "Types.AString", length: 30, probes: 9 }));
        await expect(lengths.last()).toHaveValue("30");
        await expect(panel(page).getByText("String[30]", { exact: true })).toBeVisible();
      } finally {
        await page.request.post(`${bench}/distrust`, { headers: await studioHeaders(page), data: { reason: "Bench" } });
        await page.request.post(`${bench}/discard`, { headers: await studioHeaders(page), data: { reason: "Bench" } });
      }
    },
    "Siemens",
  );
});
