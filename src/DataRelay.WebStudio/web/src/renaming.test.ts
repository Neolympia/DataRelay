import { describe, expect, it } from "vitest";
import { following, renamedTo } from "./renaming";

describe("following", () => {
  // Rule: after renames saved from the editor, while the address is on one of
  // the transaction's names and not on one older than the newest it reached,
  // the transaction is found under the name the file holds, the address's
  // first, then the others from the newest, and the editor keeps the key it
  // was opened under, through a second rename saved before the first is read
  // back, and a rename back to an earlier name; once the address is elsewhere,
  // or back on a name it left, there is nothing to follow. Tried with the file
  // read before and after the address moved. Risk: the editor opening empty
  // for a moment, or remounting and losing what was typed, between the save
  // and the file read again; or an old address showing the renamed
  // transaction for good.
  it("finds the transaction under the name the file holds and keeps the editor's key", () => {
    const once = renamedTo(null, "Load", "Unload");
    const holds = (name: string) => (each: string) => each === name;

    expect(following("Load", once, holds("Load"))).toEqual({ name: "Load", key: "Load" });
    expect(following("Load", once, holds("Unload"))).toEqual({ name: "Unload", key: "Load" });
    expect(following("Unload", once, holds("Load"))).toEqual({ name: "Load", key: "Load" });
    expect(following("Unload", once, holds("Unload"))).toEqual({ name: "Unload", key: "Load" });

    const arrived = { ...once, reached: 1 };
    expect(following("Load", arrived, holds("Unload"))).toBeNull();
    expect(following("Other", arrived, holds("Unload"))).toBeNull();
    expect(following("Unload", null, holds("Unload"))).toBeNull();

    const twice = renamedTo(arrived, "Unload", "Store");
    expect(twice).toEqual({ key: "Load", names: ["Load", "Unload", "Store"], reached: 1 });
    expect(following("Unload", twice, holds("Load"))).toEqual({ name: "Load", key: "Load" });
    expect(following("Store", twice, holds("Unload"))).toEqual({ name: "Unload", key: "Load" });

    const back = renamedTo(arrived, "Unload", "Load");
    expect(following("Unload", back, holds("Load"))).toEqual({ name: "Load", key: "Load" });
    expect(following("Load", back, holds("Load"))).toEqual({ name: "Load", key: "Load" });
  });
});
