import { describe, expect, it } from "vitest";
import { Fingerprint } from "./Fingerprint";
import { show } from "./testing";

describe("Fingerprint", () => {
  // A fingerprint's groups stand apart by space on screen only: its text, which
  // is what a copy takes, is the plain colon form, with no space or other
  // character between the groups. Risk: a fingerprint pasted into a comparison
  // or a search that no longer matches the one the PLC shows.
  it("keeps the copied text in the plain colon form", () => {
    const { container } = show(<Fingerprint hex="0F159454DFEA5E574B0775B546064FB379AD688A" />);
    expect(container.textContent).toBe("0F:15:94:54:DF:EA:5E:57:4B:07:75:B5:46:06:4F:B3:79:AD:68:8A");
  });
});
