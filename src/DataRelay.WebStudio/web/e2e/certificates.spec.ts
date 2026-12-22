import { parkPlcCertificate } from "./installation.mjs";
import { expect, pieceShown, readCatalog, signIn, test, text } from "./studio";

// The test certificate's SHA-1, as the page prints it.
const shown = "0F:15:94:54:DF:EA:5E:57:4B:07:75:B5:46:06:4F:B3:79:AD:68:8A";

// Rule: a PLC certificate the engine parked in rejected/ is listed among
// those waiting, with its fingerprint in byte pairs as its text; trusting it asks for no
// reason and moves it among the trusted; stopping trust asks to confirm and
// moves it back; discarding it removes it from the page. Risk: an operator
// who cannot let a PLC connect without touching the server's folders, or a
// page that shows a certificate somewhere it no longer is.
test("a refused PLC is trusted, distrusted and discarded from the page", async ({ page }) => {
  parkPlcCertificate();
  await signIn(page);
  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.certificates"), exact: true })
    .click();
  await expect(page).toHaveURL(/#\/certificates$/);

  // Waiting, the certificate is a tile; trusted, a row of the ledger.
  const card = page.getByRole("article").or(page.getByRole("row")).filter({ hasText: "E2E Line PLC" });
  await expect(card.getByText(shown)).toBeVisible();
  await expect(card.getByText("urn:plc:e2e")).toBeVisible();

  await card.getByRole("button", { name: text("certificates.trust"), exact: true }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog.getByRole("heading", { name: text("certificates.trustTitle", { subject: "E2E Line PLC" }) })).toBeVisible();
  await dialog.getByRole("button", { name: text("certificates.trust"), exact: true }).click();
  await expect(card.getByRole("button", { name: text("certificates.distrust") })).toBeVisible();
  await expect(page.getByText(text("certificates.noneWaiting"))).toBeVisible();

  await card.getByRole("button", { name: text("certificates.distrust") }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: text("certificates.distrust") })
    .click();
  await expect(card.getByRole("button", { name: text("certificates.trust"), exact: true })).toBeVisible();
  await expect(page.getByText(text("certificates.noneTrusted"))).toBeVisible();

  await card.getByRole("button", { name: text("certificates.discard") }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: text("certificates.discard") })
    .click();
  await expect(card).toHaveCount(0);
  await expect(page.getByText(text("certificates.noneWaiting"))).toBeVisible();
});

// Rule: each of DataRelay's own certificates is titled with the text of the
// label the server gives its protocol, then its key type; on a fresh
// installation, there is one of the first protocol of the catalog that keeps
// certificates. Risk: a certificate shown under no protocol or the wrong
// one, and a PLC told to trust a certificate meant for another.
test("DataRelay's own certificates are titled with their protocol", async ({ page }) => {
  await signIn(page);
  await page
    .getByRole("banner")
    .getByRole("button", { name: text("nav.certificates"), exact: true })
    .click();

  const keeping = (await readCatalog(page)).protocols.find((each) => each.keepsCertificates);
  if (!keeping) {
    throw new Error("The catalog offers no protocol that keeps certificates.");
  }
  const title = text("certificates.ownProtocol", { protocol: pieceShown(keeping.label), type: "" });
  const escaped = title.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  await expect(page.getByRole("heading", { level: 4, name: new RegExp(`^${escaped}\\S`) }).first()).toBeVisible();
});
